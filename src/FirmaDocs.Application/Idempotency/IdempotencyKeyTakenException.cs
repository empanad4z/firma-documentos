namespace FirmaDocs.Application.Idempotency;

/// <summary>Two requests with the same idempotency key were processed at the same time and the other one saved first.</summary>
public sealed class IdempotencyKeyTakenException(Exception innerException)
    : Exception("Another request with the same idempotency key was saved first.", innerException);
