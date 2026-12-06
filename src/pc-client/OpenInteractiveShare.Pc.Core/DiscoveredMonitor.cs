using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Core;

public sealed class DiscoveredMonitor
{
    public required string Name { get; init; }
    public required string Model { get; init; }
    public required string Host { get; init; }
    public required int Port { get; init; }
    public required int ProtocolVersion { get; init; }
    public string? TlsFingerprint { get; init; }
    public string Status => ProtocolVersion == ProtocolConstants.Version ? "Tayyor" : "Protokol mos emas";
    public string Endpoint => $"{Host}:{Port}";
}
