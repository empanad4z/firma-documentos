using System.ComponentModel;
using FirmaDocs.Application.Batches;
using FirmaDocs.Application.Listing;
using FluentValidation;

namespace FirmaDocs.Api.Batches;

/// <summary>Query string of GET /batches: the same paging as the other listings (ADR 0019).</summary>
public sealed record BatchListRequest(
    [property: Description("Page size, from 1 to 100; 20 by default.")]
    string? Limit,
    [property: Description("The previous page's nextCursor.")]
    string? Cursor,
    [property: Description("true to also answer how many batches the client has, in total.")]
    string? IncludeTotal)
{
    /// <summary>The query of a request the validator accepted.</summary>
    public BatchListQuery ToQuery() =>
        new(
            PageCursor.TryDecode(Cursor, out var cursor) ? cursor : null,
            int.TryParse(Limit, out var limit) ? limit : PageCursor.DefaultLimit,
            bool.TryParse(IncludeTotal, out var includeTotal) && includeTotal);
}

internal sealed class BatchListRequestValidator : AbstractValidator<BatchListRequest>
{
    public BatchListRequestValidator()
    {
        RuleFor(request => request.Limit)
            .Must(value => int.TryParse(value, out var limit) && limit is >= 1 and <= PageCursor.MaxLimit)
            .WithMessage($"'limit' must be a number from 1 to {PageCursor.MaxLimit}.")
            .When(request => request.Limit is not null);

        RuleFor(request => request.Cursor)
            .Must(cursor => PageCursor.TryDecode(cursor, out _))
            .WithMessage("'cursor' must be the nextCursor of a previous page, unchanged.")
            .When(request => request.Cursor is not null);

        RuleFor(request => request.IncludeTotal)
            .Must(value => bool.TryParse(value, out _))
            .WithMessage("'includeTotal' must be true or false.")
            .When(request => request.IncludeTotal is not null);
    }
}
