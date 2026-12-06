using FirmaDocs.Domain.Clients;
using FluentValidation;

namespace FirmaDocs.Api.Webhooks;

/// <summary>Body of PUT /webhook.</summary>
public sealed record WebhookRequest(string? Url)
{
    /// <summary>The URL of a request the validator accepted.</summary>
    public Uri ToUri() => new(Url!, UriKind.Absolute);
}

/// <summary>The URL's form (ADR 0020); where it points is checked when sending (ADR 0022).</summary>
internal sealed class WebhookRequestValidator : AbstractValidator<WebhookRequest>
{
    public WebhookRequestValidator() =>
        RuleFor(request => request.Url)
            .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) && Client.IsValidWebhookUrl(uri))
            .WithMessage($"'url' must be an absolute http or https URL, without user, password or fragment, of up to {Client.WebhookUrlMaxLength} characters.");
}
