using FirmaDocs.Application.Templates;
using FirmaDocs.Domain.Templates;
using FirmaDocs.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FirmaDocs.Infrastructure.Templates;

internal sealed class TemplateRepository(FirmaDocsDbContext dbContext) : ITemplateRepository
{
    public Task<FlowTemplate?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        dbContext.Templates.SingleOrDefaultAsync(template => template.Id == id, cancellationToken);

    public void Add(FlowTemplate template) => dbContext.Templates.Add(template);

    // EF Core would update only the columns that changed since the read, and a replacement saved in between would
    // keep the rest. Modified marks every column, so the UPDATE writes the template as this request defines it.
    public void Update(FlowTemplate template) => dbContext.Entry(template).State = EntityState.Modified;

    public void Remove(FlowTemplate template) => dbContext.Templates.Remove(template);
}
