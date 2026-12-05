using FirmaDocs.Application.Tenancy;

namespace FirmaDocs.Infrastructure.Tenancy;

/// <summary>No current client: queries over client data return nothing (ADR 0008, closed by default).</summary>
internal sealed class NoTenant : ICurrentTenant
{
    public static NoTenant Instance { get; } = new();

    public Guid? ClientId => null;
}
