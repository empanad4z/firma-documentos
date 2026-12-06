using FirmaDocs.Domain.Templates;

namespace FirmaDocs.Application.Templates;

/// <summary>The client's flow templates, to change them. The tenant filter finds only the client's own (ADR 0008).</summary>
public interface ITemplateRepository
{
    Task<FlowTemplate?> FindAsync(Guid id, CancellationToken cancellationToken);

    void Add(FlowTemplate template);

    void Remove(FlowTemplate template);
}
