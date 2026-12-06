using FirmaDocs.Application.Listing;

namespace FirmaDocs.Application.Templates;

/// <summary>The client's reads of its flow templates; another client's template is not found (ADR 0008).</summary>
public interface ITemplateQueries
{
    Task<TemplateView?> GetAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Newest first, paged by cursor (ADR 0019).</summary>
    Task<Page<TemplateView>> ListAsync(TemplateListQuery query, CancellationToken cancellationToken);
}

/// <param name="After">The last template of the previous page; null for the first page.</param>
/// <param name="IncludeTotal">Also count the client's templates, with one more query.</param>
public sealed record TemplateListQuery(PageCursor? After, int Limit, bool IncludeTotal);
