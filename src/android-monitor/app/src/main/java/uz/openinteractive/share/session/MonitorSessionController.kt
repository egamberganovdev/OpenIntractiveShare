package uz.openinteractive.share.session

import android.content.Context
import android.net.wifi.WifiManager
import android.os.Handler
import android.os.Looper
import android.util.Log
import uz.openinteractive.share.net.DiscoveryResponder
import uz.openinteractive.share.net.TlsIdentity
import uz.openinteractive.share.net.TlsServer
import uz.openinteractive.share.protocol.DiscoveryState
import uz.openinteractive.share.protocol.PairingManager
import uz.openinteractive.share.protocol.ServerState
import uz.openinteractive.share.protocol.SessionEndReason
import uz.openinteractive.share.protocol.VideoFrame

/**
 * Connection and session owner for the monitor app.
 *
 * It wraps the TLS server, the LAN discovery responder and the pairing code
 * bookkeeping, serializes every state transition on the main thread and is the
 * only place that opens or closes a session. The presentation layer renders
 * [MonitorState] and forwards user intent, so no two components can terminate a
 * session independently.
 */
class MonitorSessionController(
    context: Context,
    private val listener: Listener,
    private val monitorName: String,
    private val modelName: String,
    val pairing: PairingManager = PairingManager(),
    private val stateMachine: SessionStateMachine = SessionStateMachine()
) {
    interface Listener {
        fun onDiscoveryState(state: DiscoveryState, detail: String?)
        fun onServerState(state: ServerState, detail: String?)
        /** A PC requested approval; the UI must show the prompt. */
        fun onApprovalRequest(pcName: String)
        /** The approval prompt must be hidden (accepted, rejected or timed out). */
        fun onApprovalClosed()
        fun onPairRejected(reason: String)
        fun onStreamingStarted(pcName: String, tlsVersion: String, cipherSuite: String)
        /** A session ended; [wasStreaming] is false for aborted pairings. */
        fun onSessionClosed(reason: SessionEndReason, detail: String?, wasStreaming: Boolean)
        fun onVideoFrame(frame: VideoFrame)
    }

    val identity: TlsIdentity = TlsIdentity.create()

    private val handler = Handler(Looper.getMainLooper())
    private val server: TlsServer
    private val discovery: DiscoveryResponder

    private var pendingDecision: TlsServer.PairingDecision? = null
    private var closed = false

    private companion object {
        const val TAG = "OIS-Session"
    }

    /**
     * Held only while a session streams. Interactive panels otherwise drop the
     * Wi-Fi radio into power saving between frames, which stalls the transport
     * and shows up as a spurious connection loss.
     */
    private val wifiLock: WifiManager.WifiLock? = createStreamingWifiLock(context)

    val currentState: MonitorState get() = stateMachine.state
    val isStreaming: Boolean get() = stateMachine.state == MonitorState.STREAMING
    val isAwaitingApproval: Boolean get() = stateMachine.state == MonitorState.AWAITING_APPROVAL

    /** Video frames the transport had to discard because they were malformed. */
    val malformedVideoFrames: Long get() = server.malformedVideoFrameCount

    /** Sensor actions the monitor could not queue or write to the socket. */
    val inputSendFailures: Long get() = server.inputSendFailures

    init {
        server = TlsServer(pairing, identity, monitorName, object : TlsServer.Listener {
            override fun onServerState(state: ServerState, detail: String?) {
                // Every hop towards the UI is guarded: a rendering or state bug in
                // the presentation layer must never end a healthy session.
                handler.post { safeNotify { if (!closed) listener.onServerState(state, detail) } }
            }

            override fun onPairRequest(pcName: String, decision: TlsServer.PairingDecision) {
                handler.post { safeNotify { handlePairRequest(pcName, decision) } }
            }

            override fun onPairRejected(reason: String) {
                handler.post { safeNotify { handlePairRejected(reason) } }
            }

            override fun onSessionStarted(pcName: String, tlsVersion: String, cipherSuite: String) {
                handler.post { safeNotify { handleSessionStarted(pcName, tlsVersion, cipherSuite) } }
            }

            override fun onVideoFrame(frame: VideoFrame) {
                // Deliberately not marshalled: the decoder is thread-safe and the
                // frame must reach it without an extra main-thread hop.
                safeNotify { if (!closed) listener.onVideoFrame(frame) }
            }

            override fun onSessionEnded(reason: SessionEndReason, detail: String?) {
                handler.post { safeNotify { handleSessionEnded(reason, detail) } }
            }
        })

        discovery = DiscoveryResponder(
            monitorName = monitorName,
            model = modelName,
            fingerprint = identity.fingerprint,
            onState = { discoveryState, detail ->
                handler.post { if (!closed) listener.onDiscoveryState(discoveryState, detail) }
            }
        )
    }

    fun start() {
        server.start()
        discovery.start()
    }

    /** Terminates the whole connection stack; safe to call more than once. */
    fun stop() {
        if (closed) {
            return
        }
        closed = true
        handler.removeCallbacksAndMessages(null)
        pendingDecision?.reject("activity_destroyed")
        pendingDecision = null
        stateMachine.reset()
        server.stop()
        discovery.stop()
        releaseWifiLock()
    }

    fun acceptPendingApproval() {
        val decision = pendingDecision
        pendingDecision = null
        stateMachine.approvalDecided(accepted = true)
        listener.onApprovalClosed()
        decision?.accept()
    }

    fun rejectPending(reason: String) {
        val decision = pendingDecision
        pendingDecision = null
        stateMachine.approvalDecided(accepted = false)
        listener.onApprovalClosed()
        decision?.reject(reason)
    }

    /** User-initiated session end (the "Uzish" button or Back). */
    fun requestDisconnect() {
        if (stateMachine.state == MonitorState.IDLE) {
            return
        }
        server.disconnect("user")
    }

    /**
     * Sends a touch-derived sensor action to the PC. Returns false when there is
     * no streaming session or the event could not be queued at all.
     */
    fun sendSensorAction(
        action: String,
        x: Double,
        y: Double,
        deltaX: Int = 0,
        deltaY: Int = 0
    ): Boolean {
        if (stateMachine.state != MonitorState.STREAMING) {
            return false
        }
        return server.sendInput(action, x, y, deltaX, deltaY)
    }

    /**
     * High-performance Wi-Fi lock. Android 10+ exposes the low-latency mode; on
     * older panels the legacy high-performance mode is the only option.
     */
    @Suppress("DEPRECATION")
    private fun createStreamingWifiLock(context: Context): WifiManager.WifiLock? = try {
        val wifi = context.applicationContext.getSystemService(Context.WIFI_SERVICE) as? WifiManager
        val mode = if (android.os.Build.VERSION.SDK_INT >= android.os.Build.VERSION_CODES.Q) {
            WifiManager.WIFI_MODE_FULL_LOW_LATENCY
        } else {
            WifiManager.WIFI_MODE_FULL_HIGH_PERF
        }
        wifi?.createWifiLock(mode, "ois-stream")
    } catch (_: Exception) {
        null
    }

    /**
     * Runs a UI-facing callback so that an exception inside the presentation
     * layer is logged and contained instead of killing the process (and with it
     * the TLS session).
     */
    private inline fun safeNotify(block: () -> Unit) {
        try {
            block()
        } catch (e: Throwable) {
            Log.e(TAG, "UI callback failed; session state is preserved", e)
        }
    }

    private fun acquireWifiLock() {
        try {
            if (wifiLock?.isHeld == false) {
                wifiLock.acquire()
                Log.i(TAG, "Wi-Fi high-performance lock acquired for the session")
            }
        } catch (e: Exception) {
            // The lock is an optimization; the session must run without it.
            Log.w(TAG, "Wi-Fi lock acquire failed: ${e.message}")
        }
    }

    private fun releaseWifiLock() {
        try {
            if (wifiLock?.isHeld == true) {
                wifiLock.release()
                Log.i(TAG, "Wi-Fi high-performance lock released")
            }
        } catch (e: Exception) {
            Log.w(TAG, "Wi-Fi lock release failed: ${e.message}")
        }
    }

    private fun handlePairRequest(pcName: String, decision: TlsServer.PairingDecision) {
        if (closed || !stateMachine.beginApproval()) {
            decision.reject("busy")
            return
        }
        pendingDecision?.reject("superseded")
        pendingDecision = decision
        listener.onApprovalRequest(pcName)
    }

    private fun handlePairRejected(reason: String) {
        if (closed) {
            return
        }
        pendingDecision = null
        stateMachine.reset()
        listener.onApprovalClosed()
        listener.onPairRejected(reason)
    }

    private fun handleSessionStarted(pcName: String, tlsVersion: String, cipherSuite: String) {
        if (closed) {
            return
        }
        pendingDecision = null
        if (!stateMachine.sessionStarted()) {
            // Duplicate notification; the session is already streaming.
            return
        }
        acquireWifiLock()
        listener.onStreamingStarted(pcName, tlsVersion, cipherSuite)
    }

    private fun handleSessionEnded(reason: SessionEndReason, detail: String?) {
        if (closed) {
            return
        }
        pendingDecision = null
        val wasStreaming = stateMachine.sessionEnded()
        releaseWifiLock()
        // A code is single-use; a fresh one is required for every session.
        pairing.forceNew()
        listener.onApprovalClosed()
        listener.onSessionClosed(reason, detail, wasStreaming)
    }
}
