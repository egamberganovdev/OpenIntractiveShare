package uz.openinteractive.share.session

/**
 * Connection states of the monitor. Exactly one session can move through them:
 *
 *  IDLE -> AWAITING_APPROVAL -> APPROVED -> STREAMING -> IDLE
 *          (rejected/timeout) ---------------------------^
 *
 * The rules are pure Kotlin (no Android types) so duplicate and out-of-order
 * events are covered by unit tests instead of being discovered on a device.
 */
enum class MonitorState {
    IDLE,
    AWAITING_APPROVAL,
    APPROVED,
    STREAMING
}

class SessionStateMachine {
    var state: MonitorState = MonitorState.IDLE
        private set

    /**
     * A PC asked for approval. Returns false when another session is already
     * active or waiting, in which case the peer must be answered with `busy`.
     */
    fun beginApproval(): Boolean {
        if (state != MonitorState.IDLE) {
            return false
        }
        state = MonitorState.AWAITING_APPROVAL
        return true
    }

    /** The user accepted or rejected the pending request. */
    fun approvalDecided(accepted: Boolean): Boolean {
        if (state != MonitorState.AWAITING_APPROVAL) {
            return false
        }
        state = if (accepted) MonitorState.APPROVED else MonitorState.IDLE
        return true
    }

    /** The transport confirmed that video/control traffic may start. */
    fun sessionStarted(): Boolean {
        if (state == MonitorState.STREAMING) {
            return false
        }
        state = MonitorState.STREAMING
        return true
    }

    /**
     * A session (or an approved connection that never started) ended.
     * Returns true only when an actually streaming session was closed, so the
     * user is notified once and not for every teardown event.
     */
    fun sessionEnded(): Boolean {
        val wasStreaming = state == MonitorState.STREAMING
        state = MonitorState.IDLE
        return wasStreaming
    }

    /** Application shutdown; the state is irrelevant afterwards. */
    fun reset() {
        state = MonitorState.IDLE
    }
}
