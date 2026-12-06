using System.Text.Json.Serialization;

namespace OpenInteractiveShare.Protocol;

public sealed class PairRequestMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.PairRequest;
    [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; set; } = ProtocolConstants.Version;
    [JsonPropertyName("code")] public string Code { get; set; } = string.Empty;
    [JsonPropertyName("pcName")] public string PcName { get; set; } = string.Empty;
    [JsonPropertyName("pcId")] public string PcId { get; set; } = string.Empty;
    [JsonPropertyName("clientNonce")] public string ClientNonce { get; set; } = string.Empty;
}

public sealed class PairResultMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.PairResult;
    [JsonPropertyName("accepted")] public bool Accepted { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
    [JsonPropertyName("sessionId")] public string? SessionId { get; set; }
    [JsonPropertyName("sessionToken")] public string? SessionToken { get; set; }
    [JsonPropertyName("monitorName")] public string? MonitorName { get; set; }
    [JsonPropertyName("protocolVersion")] public int ProtocolVersion { get; set; } = ProtocolConstants.Version;
}

public sealed class SessionStartMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.SessionStart;
    [JsonPropertyName("sessionId")] public string SessionId { get; set; } = string.Empty;
    [JsonPropertyName("sessionToken")] public string SessionToken { get; set; } = string.Empty;
    [JsonPropertyName("width")] public int Width { get; set; }
    [JsonPropertyName("height")] public int Height { get; set; }
    [JsonPropertyName("fpsCap")] public int FpsCap { get; set; }
}

public sealed class SessionReadyMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.SessionReady;
    [JsonPropertyName("sessionId")] public string SessionId { get; set; } = string.Empty;
}

public sealed class InputMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.Input;
    [JsonPropertyName("sessionId")] public string SessionId { get; set; } = string.Empty;
    [JsonPropertyName("seq")] public long Seq { get; set; }
    [JsonPropertyName("action")] public string Action { get; set; } = string.Empty;
    [JsonPropertyName("x")] public double X { get; set; }
    [JsonPropertyName("y")] public double Y { get; set; }
    [JsonPropertyName("deltaX")] public int DeltaX { get; set; }
    [JsonPropertyName("deltaY")] public int DeltaY { get; set; }
}

public sealed class PingMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.Ping;
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
}

public sealed class PongMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.Pong;
    [JsonPropertyName("timestamp")] public long Timestamp { get; set; }
}

public sealed class DisconnectMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.Disconnect;
    [JsonPropertyName("sessionId")] public string? SessionId { get; set; }
    [JsonPropertyName("reason")] public string? Reason { get; set; }
}

public sealed class ErrorMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.Error;
    [JsonPropertyName("code")] public string Code { get; set; } = string.Empty;
    [JsonPropertyName("message")] public string Message { get; set; } = string.Empty;
}

public sealed class DiscoveryRequestMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.DiscoveryRequest;
    [JsonPropertyName("version")] public int Version { get; set; } = ProtocolConstants.Version;
    [JsonPropertyName("nonce")] public string Nonce { get; set; } = string.Empty;
}

public sealed class DiscoveryResponseMessage
{
    [JsonPropertyName("type")] public string Type { get; set; } = MessageTypes.DiscoveryResponse;
    [JsonPropertyName("version")] public int Version { get; set; } = ProtocolConstants.Version;
    [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
    [JsonPropertyName("model")] public string Model { get; set; } = string.Empty;
    [JsonPropertyName("port")] public int Port { get; set; } = ProtocolConstants.TlsPort;
    [JsonPropertyName("nonce")] public string Nonce { get; set; } = string.Empty;
    [JsonPropertyName("tlsFingerprint")] public string? TlsFingerprint { get; set; }
}
