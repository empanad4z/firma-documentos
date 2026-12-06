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

    public void Remove(FlowTemplate template) => dbContext.Templates.Remove(template);
}
