using System.Net;
using System.Net.Sockets;

namespace PulseStack.Core.Resilience;

/// <summary>
/// Connect-time guard that refuses connections to loopback, private, link-local and
/// other reserved addresses. Because the check runs on the address actually being
/// connected to, it also covers DNS rebinding and redirects to internal hosts.
/// </summary>
internal static class PublicNetworkConnectGuard
{
    public static async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        var host = context.DnsEndPoint.Host;
        var addresses = IPAddress.TryParse(host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);

        var allowed = addresses.Where(a => !IsPrivateOrReserved(a)).ToArray();
        if (allowed.Length == 0 || allowed.Length != addresses.Length)
        {
            throw new HttpRequestException(
                "Blocked connection. Requests to localhost, link-local, or private network addresses are not allowed.");
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(allowed, context.DnsEndPoint.Port, cancellationToken).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static bool IsPrivateOrReserved(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
            address = address.MapToIPv4();

        if (IPAddress.IsLoopback(address))
            return true;

        var bytes = address.GetAddressBytes();
        if (bytes.Length == 4)
        {
            return bytes[0] switch
            {
                0 => true,
                10 => true,
                100 => bytes[1] is >= 64 and <= 127,
                127 => true,
                169 => bytes[1] == 254,
                172 => bytes[1] is >= 16 and <= 31,
                192 => bytes[1] == 168,
                _ => false
            };
        }

        return address.IsIPv6LinkLocal ||
               address.IsIPv6SiteLocal ||
               address.IsIPv6Multicast ||
               address.Equals(IPAddress.IPv6Any) ||
               (bytes[0] & 0xFE) == 0xFC;
    }
}
