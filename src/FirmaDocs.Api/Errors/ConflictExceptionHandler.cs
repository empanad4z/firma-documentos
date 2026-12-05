using FirmaDocs.Application.Persistence;
using FirmaDocs.Domain;
using Microsoft.AspNetCore.Diagnostics;

namespace FirmaDocs.Api.Errors;

/// <summary>
/// The single place that answers 409 (ADR 0010): an operation the current state does not allow, with the code of the
/// rule that failed, or a document that another operation saved first.
/// </summary>
internal sealed class ConflictExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    public const string ConcurrencyConflictCode = "CONCURRENCY_CONFLICT";

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var (title, code) = exception switch
        {
            DomainException domain => ("Operation not allowed in the current state", domain.Code),
            ConcurrencyConflictException => ("The document changed; read it again and retry", ConcurrencyConflictCode),
            _ => (null, null),
        };

        if (code is null)
        {
            return false;
        }

        context.Response.StatusCode = StatusCodes.Status409Conflict;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails =
            {
                Status = StatusCodes.Status409Conflict,
                Title = title,
                Detail = exception is DomainException ? exception.Message : null,
                Extensions = { ["code"] = code },
            },
        });
    }
}
