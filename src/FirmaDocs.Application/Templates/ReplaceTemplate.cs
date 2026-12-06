using FirmaDocs.Application.Actors;
using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain.Templates;

namespace FirmaDocs.Application.Templates;

/// <summary>
/// The client replaces a whole template. Documents already sent keep their own copy (ADR 0023). If two replacements
/// arrive at the same time, the last one wins, whole.
/// </summary>
public sealed class ReplaceTemplate(ITemplateRepository templates, IUnitOfWork unitOfWork, ICurrentActor currentActor, TimeProvider time)
{
    /// <returns>The template as replaced, or null when it does not exist for this client (404, ADR 0008).</returns>
    public async Task<TemplateView?> ExecuteAsync(Guid id, TemplateDefinition definition, CancellationToken cancellationToken)
    {
        var client = currentActor.RequireClient();
        var template = await templates.FindAsync(id, cancellationToken);
        if (template is null)
        {
            return null;
        }

        template.Replace(definition, client, time.GetUtcNow());
        templates.Update(template);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // The update found no row: the template was deleted after it was read.
            return null;
        }

        return TemplateView.Of(template);
    }
}
