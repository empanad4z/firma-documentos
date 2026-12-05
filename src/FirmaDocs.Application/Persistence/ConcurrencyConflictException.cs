namespace FirmaDocs.Application.Persistence;

/// <summary>
/// Another operation saved the same document first, after this one read it (ADR 0010). The API answers 409;
/// the worker runs the job again on the current state.
/// </summary>
public sealed class ConcurrencyConflictException(Exception innerException)
    : Exception("The document changed since it was read.", innerException);
