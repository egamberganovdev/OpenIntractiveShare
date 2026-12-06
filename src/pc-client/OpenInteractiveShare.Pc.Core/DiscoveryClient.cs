using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Core;

public sealed class DiscoveryClient
{
    public string? LastError { get; private set; }

    public async Task<IReadOnlyList<DiscoveredMonitor>> DiscoverAsync(
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        LastError = null;
        var found = new Dictionary<string, DiscoveredMonitor>(StringComparer.Ordinal);
        string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
        byte[] requestBytes = ProtocolJson.SerializeToUtf8Bytes(new DiscoveryRequestMessage
        {
            Version = ProtocolConstants.Version,
            Nonce = nonce
        });

        using var udp = new UdpClient(new IPEndPoint(IPAddress.Any, 0)) { EnableBroadcast = true };
        var endpoints = GetBroadcastEndpoints();
        bool sentAny = false;

        foreach (IPAddress broadcast in endpoints)
        {
            try
            {
                await udp.SendAsync(
                    requestBytes,
                    new IPEndPoint(broadcast, ProtocolConstants.DiscoveryPort),
                    cancellationToken).ConfigureAwait(false);
                sentAny = true;
            }
            catch (SocketException ex)
            {
                LastError = $"Broadcast yuborilmadi ({broadcast}): {ex.Message}";
            }
            catch (ObjectDisposedException)
            {
                break;
            }
        }

        if (!sentAny)
        {
            LastError ??= "LAN broadcast yuborilmadi. Tarmoq ulanishini tekshiring.";
            return [];
        }

        using var receiveCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        receiveCts.CancelAfter(timeout);
        try
        {
            while (!receiveCts.IsCancellationRequested)
            {
                UdpReceiveResult result = await udp.ReceiveAsync(receiveCts.Token).ConfigureAwait(false);
                try
                {
                    DiscoveryResponseMessage response =
                        ProtocolJson.Deserialize<DiscoveryResponseMessage>(result.Buffer);
                    if (response.Type != MessageTypes.DiscoveryResponse ||
                        response.Nonce != nonce ||
                        string.IsNullOrWhiteSpace(response.Name) ||
                        response.Port is < 1 or > 65535)
                    {
                        continue;
                    }

                    string host = result.RemoteEndPoint.Address.ToString();
                    string key = $"{host}:{response.Port}";
                    found[key] = new DiscoveredMonitor
                    {
                        Name = response.Name,
                        Model = response.Model,
                        Host = host,
                        Port = response.Port,
                        ProtocolVersion = response.Version,
                        TlsFingerprint = response.TlsFingerprint
                    };
                }
                catch (ProtocolException)
                {
                    // Ignore malformed LAN replies.
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Receive window elapsed normally.
        }

        return found.Values.OrderBy(monitor => monitor.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static IReadOnlySet<IPAddress> GetBroadcastEndpoints()
    {
        var endpoints = new HashSet<IPAddress> { IPAddress.Broadcast };
        try
        {
            foreach (NetworkInterface networkInterface in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (networkInterface.OperationalStatus != OperationalStatus.Up ||
                    networkInterface.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                foreach (UnicastIPAddressInformation unicast in networkInterface.GetIPProperties().UnicastAddresses)
                {
                    if (unicast.Address.AddressFamily != AddressFamily.InterNetwork ||
                        unicast.IPv4Mask is null)
                    {
                        continue;
                    }

                    byte[] address = unicast.Address.GetAddressBytes();
                    byte[] mask = unicast.IPv4Mask.GetAddressBytes();
                    if (address.Length != 4 || mask.Length != 4)
                    {
                        continue;
                    }

                    for (int i = 0; i < 4; i++)
                    {
                        address[i] |= (byte)~mask[i];
                    }

                    endpoints.Add(new IPAddress(address));
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Fall back to 255.255.255.255.
        }

        return endpoints;
    }
}
