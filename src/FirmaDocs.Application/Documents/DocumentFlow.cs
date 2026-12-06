using FirmaDocs.Application.Templates;
using FirmaDocs.Domain.Documents;
using FirmaDocs.Domain.Templates;

namespace FirmaDocs.Application.Documents;

/// <summary>
/// The flow of a document being received: its own order and signers, or a template's filled with the signers sent
/// (ADR 0023). Shared by a single document and the documents of a batch (ADR 0024).
/// </summary>
public sealed record DocumentFlow
{
    /// <summary>The message of a template that does not exist or belongs to another client: the same for both.</summary>
    public const string TemplateNotFoundMessage = "You have no template with this id.";

    private DocumentFlow(SigningOrder signingOrder, IReadOnlyList<NewSigner> signers, bool isTemplateNotFound, IReadOnlyList<TemplateFillError> errors)
    {
        SigningOrder = signingOrder;
        Signers = signers;
        IsTemplateNotFound = isTemplateNotFound;
        TemplateErrors = errors;
    }

    public SigningOrder SigningOrder { get; }

    /// <summary>In signing order.</summary>
    public IReadOnlyList<NewSigner> Signers { get; }

    /// <summary>The client has no template with that id: 400, the same for another client's template (ADR 0023).</summary>
    public bool IsTemplateNotFound { get; }

    /// <summary>Why the signers sent do not fill the template (400, ADR 0023).</summary>
    public IReadOnlyList<TemplateFillError> TemplateErrors { get; }

    public bool IsValid => !IsTemplateNotFound && TemplateErrors.Count == 0;

    /// <summary>
    /// Reads the command's template, if any, and fills it. Run after looking up the idempotency key, so a retry gets
    /// the same answer even if the template changed since (ADR 0023).
    /// </summary>
    /// <param name="templateCache">The templates already read in this request, so a batch reads each one once.</param>
    public static async Task<DocumentFlow> ResolveAsync(
        ReceiveDocumentCommand command,
        ITemplateRepository templates,
        CancellationToken cancellationToken,
        Dictionary<Guid, FlowTemplate?>? templateCache = null)
    {
        if (command.TemplateId is not { } templateId)
        {
            return new DocumentFlow(
                command.SigningOrder ?? throw new InvalidOperationException("Without a template, the request has a signing order."),
                command.Signers,
                isTemplateNotFound: false,
                []);
        }

        FlowTemplate? template;
        if (templateCache is null || !templateCache.TryGetValue(templateId, out template))
        {
            template = await templates.FindAsync(templateId, cancellationToken);
            templateCache?.Add(templateId, template);
        }

        if (template is null)
        {
            return new DocumentFlow(default, [], isTemplateNotFound: true, []);
        }

        var fill = template.Fill(command.Signers);
        return new DocumentFlow(fill.SigningOrder, fill.Signers, isTemplateNotFound: false, fill.Errors);
    }
}
