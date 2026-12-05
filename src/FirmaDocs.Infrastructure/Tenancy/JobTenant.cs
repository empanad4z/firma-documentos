using FirmaDocs.Application.Tenancy;

namespace FirmaDocs.Infrastructure.Tenancy;

/// <summary>In the worker the current client is the one of the message being processed (ADR 0008).</summary>
internal sealed class JobTenant : ICurrentTenant
{
    public Guid? ClientId { get; private set; }

    public void Set(Guid clientId)
    {
        if (ClientId is not null && ClientId != clientId)
        {
            throw new InvalidOperationException("A job scope serves a single client.");
        }

        ClientId = clientId;
    }
}
