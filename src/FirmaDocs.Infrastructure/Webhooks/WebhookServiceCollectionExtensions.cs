using FirmaDocs.Application.Notices;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Webhooks;

public static class WebhookServiceCollectionExtensions
{
    /// <summary>The notice sender over HTTP (ADR 0020, ADR 0022), with its settings under "Webhooks". Notifier only.</summary>
    public static IServiceCollection AddWebhookSender(this IServiceCollection services)
    {
        services.AddOptions<WebhookOptions>().BindConfiguration(WebhookOptions.SectionName);
        services.AddSingleton(WebhookSenderSettings.Default);
        services.AddSingleton<IWebhookSender, HttpWebhookSender>();
        return services;
    }
}
