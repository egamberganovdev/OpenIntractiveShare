package uz.openinteractive.share.protocol

/**
 * Why a monitor session ended. Transport code reports this structured value and
 * the presentation layer decides how to phrase it, so no user-facing text is
 * produced outside `res/values/strings.xml`.
 */
enum class SessionEndReason {
    /** The user pressed "Uzish" or Back on the monitor. */
    USER_DISCONNECT,

    /** The PC asked for a clean disconnect. */
    PEER_DISCONNECT,

    /** The PC stopped answering (read timeout or missing heartbeat). */
    PEER_TIMEOUT,

    /** A wire frame or control message was invalid. */
    PROTOCOL_ERROR,

    /** The TLS transport failed (socket reset, network interruption). */
    TRANSPORT_ERROR,

    /** The PC reported a session error. */
    PEER_ERROR,

    /** The application is closing; the session is torn down with it. */
    APP_CLOSED;

    val isError: Boolean
        get() = this == PEER_TIMEOUT ||
            this == PROTOCOL_ERROR ||
            this == TRANSPORT_ERROR ||
            this == PEER_ERROR
}

/** Non-fatal problems worth showing on the idle screen. */
enum class ServerState {
    LISTENING,
    START_FAILED,
    ACCEPT_ERROR
}

/** Non-fatal problems in LAN discovery. */
enum class DiscoveryState {
    LISTENING,
    ERROR
}
