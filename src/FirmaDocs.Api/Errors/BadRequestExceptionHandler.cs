using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace FirmaDocs.Api.Errors;

/// <summary>
/// Answers a request the minimal APIs could not bind (ADR 0011). A JSON body that is not JSON, has a field of the wrong
/// type, or is missing answers 400 naming "body", as PATCH and the multipart POST do. It can only be the body: every
/// other value is read as text and checked by its validator. Any other status is kept, such as 413 for a body over the
/// server's limit. Another media type never gets here: routing answers it 415 before the endpoint.
/// </summary>
internal sealed class BadRequestExceptionHandler(IProblemDetailsService problemDetails) : IExceptionHandler
{
    private const string Body = "body";

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is not BadHttpRequestException badRequest)
        {
            return false;
        }

        // The framework's messages name the API's own types, so the error says it in its own words, with the JSON path.
        var problem = badRequest.StatusCode == StatusCodes.Status400BadRequest
            ? new HttpValidationProblemDetails(new Dictionary<string, string[]>
            {
                [Body] = [badRequest.InnerException is JsonException json
                    ? $"The body is not valid JSON, or a field has the wrong type, at {json.Path ?? "$"}."
                    : "The body must be a JSON object."],
            })
            : new ProblemDetails { Detail = badRequest.Message };

        problem.Status = badRequest.StatusCode;
        context.Response.StatusCode = badRequest.StatusCode;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            Exception = exception,
            ProblemDetails = problem,
        });
    }
}
