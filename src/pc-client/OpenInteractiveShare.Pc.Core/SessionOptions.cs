using OpenInteractiveShare.Protocol;

namespace OpenInteractiveShare.Pc.Core;

public sealed record SessionOptions
{
    public string Host { get; init; } = "127.0.0.1";
    public int Port { get; init; } = ProtocolConstants.TlsPort;
    public string PairingCode { get; init; } = string.Empty;
    /// <summary>
    /// SHA-256 fingerprint advertised by LAN discovery. When present, the TLS
    /// handshake is rejected unless the monitor presents exactly this certificate.
    /// </summary>
    public string? ExpectedTlsFingerprint { get; init; }
    public string PcName { get; init; } = Environment.MachineName;
    public string PcId { get; init; } = Convert.ToHexString(Guid.NewGuid().ToByteArray());
    public int Width { get; init; } = 1920;
    public int Height { get; init; } = 1080;
    public int FpsCap { get; init; } = 30;
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(ProtocolConstants.ConnectTimeoutSeconds);
    /// <summary>Timeout of the single retry of the TCP connect (radio wake-up, ARP).</summary>
    public TimeSpan ConnectRetryTimeout { get; init; } = TimeSpan.FromSeconds(ProtocolConstants.ConnectRetryTimeoutSeconds);
    public TimeSpan TlsHandshakeTimeout { get; init; } = TimeSpan.FromSeconds(ProtocolConstants.TlsHandshakeTimeoutSeconds);
    /// <summary>How long to wait for <c>session.ready</c> after sending <c>session.start</c>.</summary>
    public TimeSpan SessionStartTimeout { get; init; } = TimeSpan.FromSeconds(ProtocolConstants.SessionStartTimeoutSeconds);
    public TimeSpan ApprovalTimeout { get; init; } = TimeSpan.FromSeconds(ProtocolConstants.ApprovalTimeoutSeconds);
    public TimeSpan PairResultTimeout { get; init; } = TimeSpan.FromSeconds(ProtocolConstants.ApprovalTimeoutSeconds + 5);
    /// <summary>PC heartbeat interval (monitor answers each ping with a pong).</summary>
    public TimeSpan HeartbeatInterval { get; init; } = TimeSpan.FromSeconds(ProtocolConstants.HeartbeatIntervalSeconds);
    /// <summary>
    /// Liveness window. The session ends only when both directions stall for this
    /// long, or when nothing is received for twice this long.
    /// </summary>
    public TimeSpan HeartbeatTimeout { get; init; } = TimeSpan.FromSeconds(ProtocolConstants.HeartbeatTimeoutSeconds);
}

public enum SessionState
{
    Idle,
    Connecting,
    AwaitingApproval,
    StartingStream,
    Streaming,
    Disconnecting,
    Disconnected,
    Failed
}

public sealed record SessionEndedEventArgs(
    SessionEndReason Reason,
    string? Detail = null,
    Exception? Exception = null)
{
    /// <summary>True when the session ended because of a failure.</summary>
    public bool IsError => Reason.IsError();

    /// <summary>Stable diagnostic token, e.g. "peer_timeout".</summary>
    public string DiagnosticCode => Reason.ToDiagnosticCode();
}
