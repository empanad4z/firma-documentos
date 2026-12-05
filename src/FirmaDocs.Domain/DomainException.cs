namespace FirmaDocs.Domain;

/// <summary>
/// An operation the current state does not allow (ADR 0010). The code tells clients which rule failed;
/// the API answers it with 409 Conflict.
/// </summary>
public sealed class DomainException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}
