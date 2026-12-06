using FirmaDocs.Domain.Clients;

namespace FirmaDocs.Application.Clients;

/// <summary>Loads clients for the operations that change them (ADR 0009); <see cref="Persistence.IUnitOfWork"/> saves them.</summary>
public interface IClientRepository
{
    /// <summary>
    /// The client with this id, or null. Clients have no tenant filter: the caller passes the client behind the key,
    /// never one from the request (ADR 0008).
    /// </summary>
    Task<Client?> FindAsync(Guid id, CancellationToken cancellationToken);
}
