using FirmaDocs.Domain.Templates;

namespace FirmaDocs.Application.Templates;

/// <summary>The client's flow templates, to change them. The tenant filter finds only the client's own (ADR 0008).</summary>
public interface ITemplateRepository
{
    Task<FlowTemplate?> FindAsync(Guid id, CancellationToken cancellationToken);

    void Add(FlowTemplate template);

    /// <summary>
    /// Writes the whole template on the next save, not only what changed: of two replacements at the same time, the
    /// last one wins whole, never a mix of both (ADR 0023).
    /// </summary>
    void Update(FlowTemplate template);

    void Remove(FlowTemplate template);
}
