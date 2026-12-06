using FirmaDocs.Application.Persistence;

namespace FirmaDocs.Application.Templates;

/// <summary>The client deletes a template for good. Documents sent with it keep their own copy (ADR 0023).</summary>
public sealed class DeleteTemplate(ITemplateRepository templates, IUnitOfWork unitOfWork)
{
    /// <returns>False when the template does not exist for this client (404, ADR 0008).</returns>
    public async Task<bool> ExecuteAsync(Guid id, CancellationToken cancellationToken)
    {
        var template = await templates.FindAsync(id, cancellationToken);
        if (template is null)
        {
            return false;
        }

        templates.Remove(template);
        try
        {
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch (ConcurrencyConflictException)
        {
            // Another request deleted it first.
            return false;
        }

        return true;
    }
}
