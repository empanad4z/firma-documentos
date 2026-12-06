using System.ComponentModel;
using FirmaDocs.Application.Mailbox;
using FirmaDocs.Domain.Documents;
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

        routes.MapGet("/demo/mailbox", async ([Description("The signer's email.")] string? email, IDemoMailbox mailbox, HttpContext context, CancellationToken cancellationToken) =>
            {
                if (!Email.TryParse(email, out var address))
                {
                    return Results.ValidationProblem(new Dictionary<string, string[]> { ["email"] = ["The 'email' query parameter must be a valid email address."] });
                }

                var messages = await mailbox.ListAsync(address.Value, cancellationToken);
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
            .WithName("ReadDemoMailbox")
            .WithTags("Demo")
            .WithSummary("Read a signer's simulated mailbox")
            .WithDescription(
                "Demo only: the invitations a signer would have received by email, with the token in clear, newest "
                + "first. Anonymous, because it stands for the signer's own inbox.")
            .Produces<IReadOnlyList<MailboxMessageView>>()
            .ProducesValidationProblem();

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
