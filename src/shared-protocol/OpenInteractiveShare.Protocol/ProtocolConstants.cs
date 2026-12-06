namespace OpenInteractiveShare.Protocol;

/// <summary>
/// Authoritative wire-protocol constants. Mirrored in the Android client.
/// See docs/PROTOCOL.md for the normative description.
/// </summary>
public static class ProtocolConstants
{
    public const int Version = 1;

    public const int TlsPort = 47821;
    public const int DiscoveryPort = 47820;

    public const int PairingCodeExpirySeconds = 120;
    public const int MaxPairingAttempts = 5;
    public const int ApprovalTimeoutSeconds = 90;
    public const int ConnectTimeoutSeconds = 8;
    public const int ConnectRetryTimeoutSeconds = 12;
    public const int TlsHandshakeTimeoutSeconds = 10;
    /// <summary>Time allowed for the <c>session.start</c> → <c>session.ready</c> exchange.</summary>
    public const int SessionStartTimeoutSeconds = 30;

    public const int MaxControlPayloadBytes = 64 * 1024;
    public const int MaxVideoPayloadBytes = 8 * 1024 * 1024;
    public const int MaxFrameDimension = 7680;

    public const int HeartbeatIntervalSeconds = 5;
    public const int HeartbeatTimeoutSeconds = 15;

    public const int InputEventsPerSecond = 120;
    public const int InputBurst = 120;
    public const int MouseWheelNotch = 120;

    public const string ServiceName = "Open Interactive Share";
    public const string TlsServerName = "openinteractive-share.local";
}
