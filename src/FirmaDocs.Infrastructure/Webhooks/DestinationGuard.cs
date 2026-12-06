using System.Net;

namespace FirmaDocs.Infrastructure.Webhooks;

/// <summary>
/// Which IP addresses a notice may go to (ADR 0022): none in loopback, private networks, link-local (where the cloud
/// metadata at 169.254.169.254 lives), the carriers' shared network, multicast or the unspecified addresses, in IPv4
/// and IPv6. It checks the address the name resolved to, so a name that later points elsewhere does not get through.
/// </summary>
internal static class DestinationGuard
{
    private static readonly IPNetwork[] Rejected =
    [
        IPNetwork.Parse("0.0.0.0/8"), // unspecified ("this network")
        IPNetwork.Parse("10.0.0.0/8"), // private
        IPNetwork.Parse("100.64.0.0/10"), // shared by carriers (CGNAT, RFC 6598)
        IPNetwork.Parse("127.0.0.0/8"), // loopback
        IPNetwork.Parse("169.254.0.0/16"), // link-local
        IPNetwork.Parse("172.16.0.0/12"), // private
        IPNetwork.Parse("192.168.0.0/16"), // private
        IPNetwork.Parse("224.0.0.0/4"), // multicast
        IPNetwork.Parse("::/128"), // unspecified
        IPNetwork.Parse("::1/128"), // loopback
        IPNetwork.Parse("fc00::/7"), // unique local, IPv6's private networks
        IPNetwork.Parse("fe80::/10"), // link-local
        IPNetwork.Parse("ff00::/8"), // multicast
    ];

    public static bool IsAllowed(IPAddress address)
    {
        // An IPv4 address written as IPv6 (::ffff:127.0.0.1) reaches the IPv4 one.
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        return !Rejected.Any(network => network.Contains(address));
    }
}

/// <summary>The notice's destination resolved only to addresses in internal networks (ADR 0022).</summary>
internal sealed class RejectedDestinationException(string host)
    : Exception($"The notice's destination {host} is in an internal network.")
{
}
