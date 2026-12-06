namespace FirmaDocs.Api.Validation;

/// <summary>The Idempotency-Key header of the operations that create something (ADR 0015).</summary>
internal static class IdempotencyKeyHeader
{
    public const string Name = "Idempotency-Key";

    /// <returns>False when the header is sent but is not a single UUID (400).</returns>
    public static bool TryRead(HttpRequest request, out Guid? key)
    {
        key = null;
        if (!request.Headers.TryGetValue(Name, out var values))
        {
            return true;
        }

        if (values.Count == 1 && Guid.TryParseExact(values[0], "D", out var parsed))
        {
            key = parsed;
            return true;
        }

        return false;
    }

    public static IResult NotAUuid() =>
        TypedResults.ValidationProblem(new Dictionary<string, string[]>
        {
            [Name] = ["The Idempotency-Key header must be a UUID, e.g. 3f2b8c9e-6a41-4d1f-9b7e-2c5a8e0d4f13."],
        });

    /// <summary>
    /// The IETF draft answers 422: repeating the earlier answer would hide that this is another request (ADR 0015).
    /// </summary>
    public static IResult Reused(string what) =>
        TypedResults.Problem(
            statusCode: StatusCodes.Status422UnprocessableEntity,
            title: "Idempotency key already used",
            detail: $"This Idempotency-Key was used for a different request. Use a new key for a new {what}.");
}
