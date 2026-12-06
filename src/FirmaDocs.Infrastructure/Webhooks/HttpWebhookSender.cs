using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using FirmaDocs.Application.Notices;
using FirmaDocs.Application.Webhooks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FirmaDocs.Infrastructure.Webhooks;

/// <summary>
/// Sends each notice as Standard Webhooks says (ADR 0020): a POST with the webhook-id, webhook-timestamp and
/// webhook-signature headers. A single HttpClient for the whole process, which reuses connections; it never follows a
/// redirect, and it connects only after checking the address the name resolved to (ADR 0022).
/// </summary>
internal sealed partial class HttpWebhookSender : IWebhookSender, IDisposable
{
    private const string UserAgent = "FirmaDocs-Webhooks/1.0";

    private readonly HttpClient client;
    private readonly WebhookSenderSettings settings;
    private readonly TimeProvider time;
    private readonly ILogger<HttpWebhookSender> logger;

    public HttpWebhookSender(
        IOptions<WebhookOptions> options,
        WebhookSenderSettings settings,
        TimeProvider time,
        ILogger<HttpWebhookSender> logger)
    {
        this.settings = settings;
        this.time = time;
        this.logger = logger;

        var allowPrivateNetworks = options.Value.AllowPrivateNetworks;
        var handler = new SocketsHttpHandler
        {
            // A 3xx is a failure (ADR 0020): following it would also reach a destination nobody checked.
            AllowAutoRedirect = false,

            // Through a proxy, the callback would connect to the proxy and the destination would go unchecked.
            UseProxy = false,
            UseCookies = false,

            // Opens new connections now and then, so a name that changes IP is resolved and checked again.
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = (context, cancellationToken) => ConnectAsync(context, allowPrivateNetworks, cancellationToken),
        };

        // The time limit is the settings', per attempt, so the client's own one is off.
        client = new HttpClient(handler) { Timeout = System.Threading.Timeout.InfiniteTimeSpan };
    }

    public async Task<NoticeDelivery> SendAsync(WebhookNotice notice, CancellationToken cancellationToken)
    {
        var id = notice.Id.ToString();
        var timestamp = time.GetUtcNow().ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
        using var request = new HttpRequestMessage(HttpMethod.Post, notice.Url)
        {
            Content = new StringContent(notice.Payload, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("webhook-id", id);
        request.Headers.TryAddWithoutValidation("webhook-timestamp", timestamp);
        request.Headers.TryAddWithoutValidation("webhook-signature", Sign(notice.Secret, id, timestamp, notice.Payload));
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(settings.Timeout);
        try
        {
            // Only the headers: the answer's body is not read (ADR 0020).
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            return response.IsSuccessStatusCode
                ? NoticeDelivery.Delivered
                : NoticeDelivery.Failed($"HTTP {(int)response.StatusCode}");
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return NoticeDelivery.Failed(NoticeErrors.Timeout);
        }
        catch (HttpRequestException exception) when (IsRejected(exception))
        {
            LogRejected(logger, notice.Id, notice.Url.Host);
            return NoticeDelivery.Rejected;
        }
        catch (HttpRequestException exception)
        {
            return NoticeDelivery.Failed($"NETWORK {exception.HttpRequestError}");
        }
    }

    public void Dispose() => client.Dispose();

    /// <summary>
    /// "v1," and the HMAC-SHA256, in base64, of "{id}.{timestamp}.{body}" with the secret's bytes (Standard Webhooks).
    /// </summary>
    internal static string Sign(string secret, string id, string timestamp, string payload)
    {
        var key = Convert.FromBase64String(secret[WebhookSecret.Prefix.Length..]);
        var signature = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{id}.{timestamp}.{payload}"));
        return "v1," + Convert.ToBase64String(signature);
    }

    /// <summary>
    /// Resolves the name, keeps only the addresses the guard allows and connects to one of them, the same that were
    /// checked (ADR 0022). Runs within the attempt's time limit.
    /// </summary>
    private static async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context, bool allowPrivateNetworks, CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host.Trim('[', ']');
        var addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, cancellationToken);
        var allowed = allowPrivateNetworks ? addresses : [.. addresses.Where(DestinationGuard.IsAllowed)];
        if (allowed.Length == 0)
        {
            throw new RejectedDestinationException(host);
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static bool IsRejected(Exception exception)
    {
        for (var inner = exception.InnerException; inner is not null; inner = inner.InnerException)
        {
            if (inner is RejectedDestinationException)
            {
                return true;
            }
        }

        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Notice {NoticeId} was not sent: its destination {Host} is in an internal network.")]
    private static partial void LogRejected(ILogger logger, Guid noticeId, string host);
}
