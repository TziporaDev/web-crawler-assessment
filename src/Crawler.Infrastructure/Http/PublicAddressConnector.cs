using System.Net;
using System.Net.Sockets;
using Crawler.Core;

namespace Crawler.Infrastructure.Http;

/// <summary>
/// SSRF protection for every new connection, also after a redirect: a public name can resolve to a private IP.
/// </summary>
public static class PublicAddressConnector
{
    public static async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        if (addresses.Any(InternalNetwork.IsInternalAddress))
        {
            throw new PermanentFetchException("is blocked: the host resolves to a private network address");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            // Connect to the addresses we checked. Using the name would resolve it again,
            // and the second answer could be a private IP (DNS rebinding).
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}
