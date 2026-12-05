using FirmaDocs.Application.Mailbox;
using FirmaDocs.Infrastructure.Mailbox;
using Microsoft.Extensions.Options;

namespace FirmaDocs.Api.Mailbox;

/// <summary>
/// GET /demo/mailbox?email=...: the emails a signer would have received, with their tokens in clear (ADR 0007,
/// ADR 0016). Anonymous because it stands for the signer's own inbox, outside the platform; mapped only when
/// DemoMailbox:Enabled is true, which only the demo compose does. Otherwise the mailbox stores nothing either.
/// </summary>
public static class MailboxEndpoints
{
    public static IEndpointRouteBuilder MapDemoMailbox(this IEndpointRouteBuilder routes)
    {
        if (!routes.ServiceProvider.GetRequiredService<IOptions<DemoMailboxOptions>>().Value.Enabled)
        {
            return routes;
        }

        routes.MapGet("/demo/mailbox", async (string? email, IDemoMailbox mailbox, HttpContext context, CancellationToken cancellationToken) =>
            {
                if (string.IsNullOrWhiteSpace(email))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["The 'email' query parameter is required."] });
                }

                var messages = await mailbox.ListAsync(email, cancellationToken);
                context.Response.Headers.CacheControl = "no-store";
                return Results.Ok(messages.Select(message => new MailboxMessageView(
                    message.To,
                    $"Documento por firmar: {message.DocumentTitle}",
                    message.SignerName,
                    message.DocumentId,
                    message.SignerId,
                    message.Token,
                    message.TokenExpiresAt,
                    message.SentAt)));
            })
            .AllowAnonymous()
            .WithName("ReadDemoMailbox");

        return routes;
    }
}

public sealed record MailboxMessageView(
    string To,
    string Subject,
    string SignerName,
    Guid DocumentId,
    Guid SignerId,
    string Token,
    DateTimeOffset TokenExpiresAt,
    DateTimeOffset SentAt);
