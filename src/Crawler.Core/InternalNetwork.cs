using System.Net;

namespace Crawler.Core;

/// <summary>SSRF protection: tells if an address belongs to this machine or a private network.</summary>
public static class InternalNetwork
{
    private static readonly IPNetwork[] BlockedNetworks =
    [
        IPNetwork.Parse("0.0.0.0/8"),
        IPNetwork.Parse("10.0.0.0/8"),
        IPNetwork.Parse("127.0.0.0/8"),
        IPNetwork.Parse("169.254.0.0/16"), // includes the cloud metadata address 169.254.169.254
        IPNetwork.Parse("172.16.0.0/12"),
        IPNetwork.Parse("192.168.0.0/16"),
        IPNetwork.Parse("::/128"),
        IPNetwork.Parse("::1/128"),
        IPNetwork.Parse("fc00::/7"),  // IPv6 private
        IPNetwork.Parse("fe80::/10")  // IPv6 link-local
    ];

    /// <summary>
    /// Checks the text of the URL only (no DNS lookup, so it stays pure). A public name can still
    /// resolve to a private IP: the worker must check the resolved address before it connects.
    /// </summary>
    public static bool IsInternalHost(Uri url)
    {
        var host = url.DnsSafeHost.TrimEnd('.');
        return host.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var address) && IsInternalAddress(address));
    }

    public static bool IsInternalAddress(IPAddress address)
    {
        // ::ffff:127.0.0.1 is 127.0.0.1 written as IPv6.
        var ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        return BlockedNetworks.Any(network => network.Contains(ip));
    }
}
