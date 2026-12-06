namespace OpenInteractiveShare.Protocol;

public static class MessageTypes
{
    public const string PairRequest = "pair.request";
    public const string PairResult = "pair.result";
    public const string SessionStart = "session.start";
    public const string SessionReady = "session.ready";
    public const string Input = "input";
    public const string Ping = "ping";
    public const string Pong = "pong";
    public const string Disconnect = "disconnect";
    public const string Error = "error";

    public const string DiscoveryRequest = "discovery.request";
    public const string DiscoveryResponse = "discovery.response";
}

public static class InputActions
{
    public const string Click = "click";
    public const string Down = "down";
    public const string Move = "move";
    public const string Up = "up";
    public const string RightClick = "rightclick";
    public const string Scroll = "scroll";
    public const string Cancel = "cancel";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Click, Down, Move, Up, RightClick, Scroll, Cancel
    };
}

public static class PairRejectReasons
{
    public const string InvalidCode = "invalid_code";
    public const string ExpiredCode = "expired_code";
    public const string TooManyAttempts = "too_many_attempts";
    public const string Rejected = "rejected";
    public const string Timeout = "approval_timeout";
    public const string Busy = "busy";
    public const string InvalidRequest = "invalid_request";
    public const string ProtocolMismatch = "protocol_mismatch";
}
