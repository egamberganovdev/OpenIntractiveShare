namespace OpenInteractiveShare.Pc.Core;

/// <summary>
/// Structured reason why a session ended. The transport layer never produces
/// user-facing text: the presentation layer maps this value to a localized
/// message (see the PC localization resources). [Detail] carries the
/// machine-readable extra information (protocol error text, monitor error code,
/// rejection reason) when there is any.
/// </summary>
public enum SessionEndReason
{
    /// <summary>The PC user pressed "Uzish" or closed the window.</summary>
    UserDisconnect,

    /// <summary>The monitor closed the connection cleanly.</summary>
    PeerClosed,

    /// <summary>The monitor sent <c>disconnect{reason:"user"}</c>.</summary>
    PeerDisconnect,

    /// <summary>The monitor sent <c>disconnect</c> with another reason.</summary>
    PeerSessionEnded,

    /// <summary>The monitor sent an <c>error</c> message.</summary>
    PeerError,

    /// <summary>No heartbeat/pong arrived within the timeout.</summary>
    PeerTimeout,

    /// <summary>A malformed frame, or too many protocol errors accumulated.</summary>
    ProtocolError,

    /// <summary>The TLS/TCP transport failed.</summary>
    TransportError,

    /// <summary>The video writer loop failed.</summary>
    VideoSendFailed,

    /// <summary>The heartbeat loop failed.</summary>
    HeartbeatError
}

public static class SessionEndReasonExtensions
{
    /// <summary>True when the reason is a failure rather than a normal end.</summary>
    public static bool IsError(this SessionEndReason reason) => reason switch
    {
        SessionEndReason.UserDisconnect => false,
        SessionEndReason.PeerClosed => false,
        SessionEndReason.PeerDisconnect => false,
        SessionEndReason.PeerSessionEnded => false,
        _ => true
    };

    /// <summary>Stable diagnostic token for logs and test output.</summary>
    public static string ToDiagnosticCode(this SessionEndReason reason) => reason switch
    {
        SessionEndReason.UserDisconnect => "user_disconnect",
        SessionEndReason.PeerClosed => "peer_closed",
        SessionEndReason.PeerDisconnect => "peer_disconnect",
        SessionEndReason.PeerSessionEnded => "peer_session_ended",
        SessionEndReason.PeerError => "peer_error",
        SessionEndReason.PeerTimeout => "peer_timeout",
        SessionEndReason.ProtocolError => "protocol_error",
        SessionEndReason.TransportError => "transport_error",
        SessionEndReason.VideoSendFailed => "video_send_failed",
        SessionEndReason.HeartbeatError => "heartbeat_error",
        _ => "unknown"
    };
}
