namespace FirmaDocs.Application.Tenancy;

/// <summary>
/// The client whose data the current operation may see (ADR 0008). The API takes it from the authenticated key and
/// the worker from the message it processes. Without a client, queries over client data return nothing.
/// </summary>
public interface ICurrentTenant
{
    Guid? ClientId { get; }
}
