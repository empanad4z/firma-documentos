using FirmaDocs.Application.Listing;
using FirmaDocs.Application.Templates;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Templates;

/// <summary>The client's reads of its templates. The tenant filter hides other clients' templates (ADR 0008).</summary>
internal sealed class TemplateQueries(FirmaDocsDbContext dbContext) : ITemplateQueries
{
    public async Task<TemplateView?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        await dbContext.Templates.AsNoTracking().SingleOrDefaultAsync(template => template.Id == id, cancellationToken) is { } template
            ? TemplateView.Of(template)
            : null;

    /// <summary>Newest first after the cursor, as the document listings (ADR 0019); the total ignores the cursor.</summary>
    public async Task<Page<TemplateView>> ListAsync(TemplateListQuery query, CancellationToken cancellationToken)
    {
        var templates = dbContext.Templates.AsNoTracking();
        int? total = query.IncludeTotal ? await templates.CountAsync(cancellationToken) : null;

        if (query.After is { } after)
        {
            // Row value comparison, which the (client_id, created_at, id) index answers directly.
            templates = templates.Where(template =>
                EF.Functions.LessThan(
                    ValueTuple.Create(template.CreatedAt, template.Id),
                    ValueTuple.Create(after.CreatedAt, after.Id)));
        }

        // One more than the page, to know whether there is a next one.
        var rows = await templates
            .OrderByDescending(template => template.CreatedAt)
            .ThenByDescending(template => template.Id)
            .Take(query.Limit + 1)
            .ToListAsync(cancellationToken);

        var items = rows.Take(query.Limit).Select(TemplateView.Of).ToList();
        var nextCursor = rows.Count > query.Limit ? new PageCursor(items[^1].CreatedAt, items[^1].Id).Encode() : null;
        return new Page<TemplateView>(items, nextCursor, total);
    }
}
