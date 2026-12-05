using FluentValidation;

namespace FirmaDocs.Api.Validation;

/// <summary>
/// Validates every argument of a group's endpoints that has a FluentValidation validator, a JSON body or a listing's
/// query string, and answers 400 with the fields named as in the JSON before the endpoint runs (ADR 0011). A multipart
/// body calls its validator directly.
/// </summary>
internal sealed class RequestValidationFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        foreach (var argument in context.Arguments)
        {
            if (argument is null
                || context.HttpContext.RequestServices.GetService(typeof(IValidator<>).MakeGenericType(argument.GetType())) is not IValidator validator)
            {
                continue;
            }

            var result = await validator.ValidateAsync(new ValidationContext<object>(argument), context.HttpContext.RequestAborted);
            if (!result.IsValid)
            {
                return TypedResults.ValidationProblem(result.ToDictionary());
            }
        }

        return await next(context);
    }
}

internal static class RequestValidationFilterExtensions
{
    public static RouteGroupBuilder WithRequestValidation(this RouteGroupBuilder group) =>
        group.AddEndpointFilter<RequestValidationFilter>();
}
