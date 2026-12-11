using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

internal sealed record DiscoveredTv(string Address, string? Name);

internal static class TvDiscovery
{
    private const string SearchTarget = "urn:lge-com:service:webos-second-screen:1";
    private static readonly IPEndPoint MulticastEndpoint = new(IPAddress.Parse("239.255.255.250"), 1900);
    private static readonly byte[] SearchMessage = Encoding.ASCII.GetBytes(
        "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\n" +
        $"MAN: \"ssdp:discover\"\r\nMX: 2\r\nST: {SearchTarget}\r\n\r\n");

    public static async Task<DiscoveredTv[]> SearchAsync(CancellationToken cancellationToken)
    {
        var interfaces = NetworkInterface.GetAllNetworkInterfaces()
            .Where(adapter => adapter.OperationalStatus == OperationalStatus.Up &&
                adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback && adapter.SupportsMulticast)
            .SelectMany(adapter => adapter.GetIPProperties().UnicastAddresses)
            .Select(local => local.Address)
            .Where(address => address.AddressFamily == AddressFamily.InterNetwork)
            .Distinct()
            .ToArray();

        using var window = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        window.CancelAfter(TimeSpan.FromSeconds(3));
        var results = await Task.WhenAll(interfaces.Select(address => SearchInterfaceAsync(address, window.Token)));
        cancellationToken.ThrowIfCancellationRequested();

        return results.SelectMany(devices => devices)
            .GroupBy(tv => tv.Address)
            .Select(group => group.FirstOrDefault(tv => tv.Name is not null) ?? group.First())
            .OrderBy(tv => tv.Name ?? "", StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(tv => tv.Address, StringComparer.Ordinal)
            .ToArray();
    }

    private static async Task<IReadOnlyCollection<DiscoveredTv>> SearchInterfaceAsync(IPAddress localAddress,
        CancellationToken cancellationToken)
    {
        var devices = new Dictionary<string, DiscoveredTv>();
        try
        {
            using var client = new UdpClient(new IPEndPoint(localAddress, 0));
            client.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, localAddress.GetAddressBytes());
            await client.SendAsync(SearchMessage.AsMemory(), MulticastEndpoint, cancellationToken);

            while (true)
            {
                var reply = await client.ReceiveAsync(cancellationToken);
                var address = reply.RemoteEndPoint.Address.ToString();
                if (!TvProfileStore.TryParseAddress(address, out _) || !TryReadReply(reply.Buffer, out var name))
                    continue;

                if (name is not null || !devices.ContainsKey(address))
                    devices[address] = new DiscoveredTv(address, name);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // End of the receive window.
        }
        catch (SocketException)
        {
            // An adapter can disappear or reject multicast while another still works.
        }

        return devices.Values;
    }

    private static bool TryReadReply(byte[] packet, out string? name)
    {
        name = null;
        if (packet.Length > 8192)
            return false;

        var lines = Encoding.UTF8.GetString(packet).Split('\n', StringSplitOptions.TrimEntries);
        if (!lines[0].StartsWith("HTTP/1.1 200 ", StringComparison.OrdinalIgnoreCase))
            return false;

        var matchesService = false;
        foreach (var line in lines.Skip(1))
        {
            var separator = line.IndexOf(':');
            if (separator < 0)
                continue;

            var header = line[..separator];
            var value = line[(separator + 1)..].Trim();
            if (header.Equals("ST", StringComparison.OrdinalIgnoreCase))
                matchesService |= value.Equals(SearchTarget, StringComparison.OrdinalIgnoreCase);
            if (header.Equals("DLNADeviceName.lge.com", StringComparison.OrdinalIgnoreCase) && value.Length is > 0 and <= 512)
                name = Uri.UnescapeDataString(value);
        }

        return matchesService;
    }
}
