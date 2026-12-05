using FirmaDocs.Application.Mailbox;
using Microsoft.Extensions.DependencyInjection;

namespace FirmaDocs.Infrastructure.Mailbox;

public static class MailboxServiceCollectionExtensions
{
    /// <summary>
    /// Registers the simulated mailbox, which writes only when DemoMailbox:Enabled is true (ADR 0007, ADR 0016).
    /// Requires <c>AddPersistence</c>. Only the API issues signer tokens.
    /// </summary>
    public static IServiceCollection AddDemoMailbox(this IServiceCollection services)
    {
        services.AddOptions<DemoMailboxOptions>().BindConfiguration(DemoMailboxOptions.SectionName);
        services.AddScoped<IDemoMailbox, DemoMailbox>();
        return services;
    }
}
