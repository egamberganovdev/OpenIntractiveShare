package uz.openinteractive.share.net

import java.io.BufferedInputStream
import java.io.BufferedOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.net.Socket
import java.net.SocketException
import java.net.SocketTimeoutException
import android.util.Log
import java.security.MessageDigest
import java.security.SecureRandom
import java.util.Base64
import java.util.UUID
import java.util.concurrent.ArrayBlockingQueue
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.Semaphore
import java.util.concurrent.ThreadPoolExecutor
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import javax.net.ssl.SSLServerSocket
import javax.net.ssl.SSLSocket
import kotlin.concurrent.thread
import org.json.JSONObject
import uz.openinteractive.share.protocol.FrameReader
import uz.openinteractive.share.protocol.FrameWriter
import uz.openinteractive.share.protocol.InputActions
import uz.openinteractive.share.protocol.Messages
import uz.openinteractive.share.protocol.PairValidation
import uz.openinteractive.share.protocol.PairingManager
import uz.openinteractive.share.protocol.Protocol
import uz.openinteractive.share.protocol.ProtocolException
import uz.openinteractive.share.protocol.ServerState
import uz.openinteractive.share.protocol.SessionEndReason
import uz.openinteractive.share.protocol.SessionGate
import uz.openinteractive.share.protocol.VideoFrame
import uz.openinteractive.share.protocol.VideoFrameCodec
import uz.openinteractive.share.protocol.parseJson

/**
 * Monitor-side TLS server. One approved session is allowed at a time. Video is
 * received from the PC; sensor input and pongs are sent back over the same TLS
 * connection. No pairing code or session token is ever written to logs.
 *
 * Stability rules enforced here:
 *  - a failure raised by the application listener (decoding, UI, statistics)
 *    never ends the transport session;
 *  - a malformed video frame is counted and skipped, and only a sustained run of
 *    malformed frames is treated as a protocol error;
 *  - the session is torn down from exactly one place per condition, and every
 *    teardown path reports one structured reason to the listener.
 */
class TlsServer(
    private val pairing: PairingManager,
    private val identity: TlsIdentity,
    private val monitorName: String,
    private val listener: Listener
) {
    interface Listener {
        fun onServerState(state: ServerState, detail: String?)
        fun onPairRequest(pcName: String, decision: PairingDecision)
        fun onPairRejected(reason: String)
        fun onSessionStarted(pcName: String, tlsVersion: String, cipherSuite: String)
        fun onVideoFrame(frame: VideoFrame)

        /**
         * The session (or an approved connection that never started streaming)
         * is over. Reported exactly once per connection.
         */
        fun onSessionEnded(reason: SessionEndReason, detail: String?)
    }

    class PairingDecision internal constructor(private val latch: CountDownLatch) {
        @Volatile
        var accepted: Boolean = false
            private set

        @Volatile
        var rejectReason: String = "rejected"
            private set

        private val decided = AtomicBoolean(false)

        fun accept() {
            if (decided.compareAndSet(false, true)) {
                accepted = true
                latch.countDown()
            }
        }

        fun reject(reason: String = "rejected") {
            if (decided.compareAndSet(false, true)) {
                accepted = false
                rejectReason = reason
                latch.countDown()
            }
        }

        internal fun await(timeoutMs: Long): Boolean =
            latch.await(timeoutMs, TimeUnit.MILLISECONDS)
    }

    private val running = AtomicBoolean(false)

    private companion object {
        const val TAG = "OIS-Net"
    }

    private val sessionGate = SessionGate()
    private val connectionSlots = Semaphore(4)
    private val writeLock = Any()
    private val inputSequence = AtomicLong(0)
    private val clientExecutor = Executors.newCachedThreadPool { runnable ->
        Thread(runnable, "ois-client").apply { isDaemon = true }
    }
    private val inputQueue = ThreadPoolExecutor(
        1,
        1,
        0L,
        TimeUnit.MILLISECONDS,
        ArrayBlockingQueue(64),
        { runnable -> Thread(runnable, "ois-input").apply { isDaemon = true } },
        ThreadPoolExecutor.DiscardPolicy()
    )

    @Volatile
    private var serverSocket: SSLServerSocket? = null

    @Volatile
    private var activeSocket: SSLSocket? = null

    @Volatile
    private var activeWriter: FrameWriter? = null

    @Volatile
    private var activeSessionId: String? = null

    @Volatile
    private var activePcName: String? = null

    /** Set when this side decides to end the session, so the reason is reported. */
    @Volatile
    private var localEndReason: SessionEndReason? = null



    private var acceptThread: Thread? = null

    /** Consecutive malformed frames; reset by every valid frame. */
    private val malformedVideoFrames = AtomicLong(0)
    private val malformedVideoFramesTotal = AtomicLong(0)
    private val inputFailures = AtomicLong(0)

    /** Video frames discarded because they were malformed (cumulative). */
    val malformedVideoFrameCount: Long get() = malformedVideoFramesTotal.get()

    /** Sensor actions that could not even be queued or written (cumulative). */
    val inputSendFailures: Long get() = inputFailures.get()

    fun start() {
        if (!running.compareAndSet(false, true)) {
            return
        }

        try {
            val socket = identity.createServerSocket(Protocol.TLS_PORT)
            serverSocket = socket
            acceptThread = thread(name = "ois-tls-accept", isDaemon = true) {
                acceptLoop(socket)
            }
            Log.i(TAG, "TLS server listening on ${Protocol.TLS_PORT}")
            listener.onServerState(ServerState.LISTENING, Protocol.TLS_PORT.toString())
        } catch (e: Exception) {
            running.set(false)
            Log.e(TAG, "TLS server failed to start on ${Protocol.TLS_PORT}: ${e.message}")
            listener.onServerState(ServerState.START_FAILED, e.message)
        }
    }

    /** Idempotent shutdown. Called when the application closes. */
    fun stop() {
        val wasRunning = running.getAndSet(false)
        localEndReason = SessionEndReason.APP_CLOSED
        closeQuietly(serverSocket)
        serverSocket = null
        val socket = activeSocket
        activeSocket = null
        activeWriter = null
        activeSessionId = null
        activePcName = null
        closeQuietly(socket)
        inputQueue.shutdownNow()
        clientExecutor.shutdownNow()
        if (wasRunning) {
            try {
                acceptThread?.join(1000)
            } catch (_: InterruptedException) {
                Thread.currentThread().interrupt()
            }
        }
        acceptThread = null
    }

    /**
     * Sends one sensor action (touch-derived input) to the PC. Returns false only
     * when the event could not be queued at all; a broken transport is reported
     * by the read loop, which ends the session once with an error reason.
     */
    fun sendInput(
        action: String,
        x: Double,
        y: Double,
        deltaX: Int = 0,
        deltaY: Int = 0
    ): Boolean {
        if (!x.isFinite() || !y.isFinite() || x < 0.0 || x > 1.0 || y < 0.0 || y > 1.0) {
            inputFailures.incrementAndGet()
            return false
        }
        if (action !in InputActions.ALL) {
            inputFailures.incrementAndGet()
            return false
        }

        val seq = inputSequence.incrementAndGet()
        val critical = action == InputActions.UP || action == InputActions.CANCEL
        if (critical) {
            // A release must not sit behind a backlog of move events.
            inputQueue.queue.clear()
        }

        return try {
            inputQueue.execute {
                val writer = activeWriter ?: return@execute
                val sessionId = activeSessionId ?: return@execute
                synchronized(writeLock) {
                    try {
                        writer.writeJson(
                            Messages.input(sessionId, seq, action, x, y, deltaX, deltaY)
                        )
                    } catch (_: Exception) {
                        inputFailures.incrementAndGet()
                        // The read loop observes the broken socket and ends the
                        // session with a transport reason.
                    }
                }
            }
            true
        } catch (_: RejectedExecutionException) {
            inputFailures.incrementAndGet()
            false
        }
    }

    /**
     * Requests a clean session end on user action. The read loop performs the
     * actual cleanup so the UI receives exactly one onSessionEnded callback.
     */
    fun disconnect(reason: String = "user") {
        localEndReason = SessionEndReason.USER_DISCONNECT
        val writer = activeWriter
        val sessionId = activeSessionId
        if (writer != null && sessionId != null) {
            try {
                synchronized(writeLock) {
                    writer.writeJson(Messages.disconnect(sessionId, reason))
                }
            } catch (_: Exception) {
            }
        }
        closeQuietly(activeSocket)
    }

    fun isSessionActive(): Boolean = sessionGate.isActive()

    private fun acceptLoop(socket: SSLServerSocket) {
        while (running.get()) {
            val client = try {
                socket.accept() as? SSLSocket
            } catch (e: SocketException) {
                if (running.get()) {
                    listener.onServerState(ServerState.ACCEPT_ERROR, e.message)
                }
                break
            } catch (e: Exception) {
                if (running.get()) {
                    listener.onServerState(ServerState.ACCEPT_ERROR, e.message)
                }
                continue
            } ?: continue

            if (!connectionSlots.tryAcquire()) {
                closeQuietly(client)
                continue
            }

            try {
                clientExecutor.execute {
                    try {
                        handleClient(client)
                    } finally {
                        connectionSlots.release()
                    }
                }
            } catch (_: RejectedExecutionException) {
                connectionSlots.release()
                closeQuietly(client)
            }
        }
    }

    private fun handleClient(socket: SSLSocket) {
        var gateHeld = false
        var pairApproved = false
        var sessionStarted = false
        var writer: FrameWriter? = null
        var endReason = SessionEndReason.TRANSPORT_ERROR
        var endDetail: String? = null
        var pcName = ""

        try {
            socket.soTimeout = 10_000
            socket.tcpNoDelay = true
            socket.receiveBufferSize = 512 * 1024
            socket.sendBufferSize = 256 * 1024
            socket.configureServer()
            socket.startHandshake()
            socket.soTimeout = 0
            Log.i(
                TAG,
                "client connected: remote=${socket.inetAddress?.hostAddress} " +
                    "tls=${socket.session.protocol} cipher=${socket.session.cipherSuite}"
            )

            val reader = FrameReader(DataInputStream(BufferedInputStream(socket.inputStream, 65536)))
            writer = FrameWriter(DataOutputStream(BufferedOutputStream(socket.outputStream, 16384)))

            val first = reader.readFrame() ?: throw ProtocolException("Pair so'rovi kelmadi.")
            if (first.type != Protocol.FRAME_JSON) {
                throw ProtocolException("Pair so'rovi JSON bo'lishi kerak.")
            }

            val requestJson = parseJson(first.payload)
            val request = Messages.parsePairRequest(requestJson)
            pcName = request.pcName.take(64)
            Log.i(TAG, "pair.request received (pcName length=${pcName.length}, protocol=${request.protocolVersion})")

            if (request.protocolVersion != Protocol.VERSION) {
                sendPairResult(writer, accepted = false, reason = "protocol_mismatch")
                endReason = SessionEndReason.PROTOCOL_ERROR
                endDetail = "protocol_mismatch"
                listener.onPairRejected("protocol_mismatch")
                return
            }
            if (request.code.length != 6 || request.code.any { it !in '0'..'9' } ||
                request.pcName.isBlank() || request.pcId.isBlank()
            ) {
                sendPairResult(writer, accepted = false, reason = "invalid_request")
                endReason = SessionEndReason.PROTOCOL_ERROR
                endDetail = "invalid_request"
                listener.onPairRejected("invalid_request")
                return
            }

            when (pairing.validate(request.code)) {
                PairValidation.OK -> Unit
                PairValidation.LOCKED -> {
                    sendPairResult(writer, accepted = false, reason = "too_many_attempts")
                    endReason = SessionEndReason.PROTOCOL_ERROR
                    endDetail = "too_many_attempts"
                    listener.onPairRejected("too_many_attempts")
                    return
                }
                PairValidation.EXPIRED -> {
                    sendPairResult(writer, accepted = false, reason = "expired_code")
                    endReason = SessionEndReason.PROTOCOL_ERROR
                    endDetail = "expired_code"
                    listener.onPairRejected("expired_code")
                    return
                }
                PairValidation.INVALID -> {
                    sendPairResult(writer, accepted = false, reason = "invalid_code")
                    endReason = SessionEndReason.PROTOCOL_ERROR
                    endDetail = "invalid_code"
                    listener.onPairRejected("invalid_code")
                    return
                }
            }

            if (!sessionGate.tryOpen()) {
                sendPairResult(writer, accepted = false, reason = "busy")
                endReason = SessionEndReason.PROTOCOL_ERROR
                endDetail = "busy"
                listener.onPairRejected("busy")
                return
            }
            gateHeld = true

            // The code is single-use once it reaches the approval prompt.
            pairing.invalidate()

            val decision = PairingDecision(CountDownLatch(1))
            notifyListener { listener.onPairRequest(pcName.ifBlank { "Kompyuter" }, decision) }
            val decided = decision.await(Protocol.APPROVAL_TIMEOUT_MS)
            if (!decided || !decision.accepted) {
                val reason = if (!decided) "approval_timeout" else decision.rejectReason
                sendPairResult(writer, accepted = false, reason = reason)
                endReason = SessionEndReason.PEER_DISCONNECT
                endDetail = reason
                listener.onPairRejected(reason)
                return
            }

            val sessionId = UUID.randomUUID().toString().replace("-", "")
            val tokenBytes = ByteArray(32).also { SecureRandom().nextBytes(it) }
            val token = Base64.getUrlEncoder().withoutPadding().encodeToString(tokenBytes)

            activeSocket = socket
            activeWriter = writer
            activeSessionId = sessionId
            activePcName = pcName.ifBlank { "Kompyuter" }
            inputSequence.set(0)
            localEndReason = null

            sendPairResult(
                writer,
                accepted = true,
                sessionId = sessionId,
                sessionToken = token
            )
            pairApproved = true

            socket.soTimeout = Protocol.SESSION_START_TIMEOUT_MS
            val startFrame = reader.readFrame() ?: throw ProtocolException("Sessiya boshlanmadi.")
            if (startFrame.type != Protocol.FRAME_JSON) {
                throw ProtocolException("session.start JSON emas.")
            }
            val start = Messages.parseSessionStart(parseJson(startFrame.payload))
            val tokenMatches = MessageDigest.isEqual(
                token.toByteArray(Charsets.US_ASCII),
                start.sessionToken.toByteArray(Charsets.US_ASCII)
            )
            if (start.sessionId != sessionId || !tokenMatches) {
                sendJson(writer, Messages.error("auth", "Sessiya tokeni noto'g'ri."))
                throw ProtocolException("Sessiya tokeni mos emas.")
            }
            if (start.width !in 64..Protocol.MAX_FRAME_DIMENSION ||
                start.height !in 64..Protocol.MAX_FRAME_DIMENSION ||
                start.fpsCap !in 1..60
            ) {
                throw ProtocolException("Sessiya o'lchamlari noto'g'ri.")
            }

            sendJson(writer, Messages.sessionReady(sessionId))
            sessionStarted = true
            Log.i(TAG, "session.ready sent (${start.width}x${start.height}, fpsCap=${start.fpsCap})")
            endReason = SessionEndReason.TRANSPORT_ERROR
            endDetail = null
            socket.soTimeout = Protocol.HEARTBEAT_TIMEOUT_MS
            notifyListener {
                listener.onSessionStarted(
                    activePcName ?: "Kompyuter",
                    socket.session.protocol,
                    socket.session.cipherSuite
                )
            }

            while (running.get()) {
                val frame = reader.readFrame() ?: break
                if (frame.type == Protocol.FRAME_VIDEO) {
                    val video = try {
                        VideoFrameCodec.parse(frame.payload)
                    } catch (e: ProtocolException) {
                        // A single corrupt frame must not end an active session:
                        // only a sustained run of them is a protocol failure.
                        val total = malformedVideoFramesTotal.incrementAndGet()
                        val consecutive = malformedVideoFrames.incrementAndGet()
                        if (total == 1L || total % 100L == 0L) {
                            Log.w(TAG, "malformed video frame dropped (total=$total, consecutive=$consecutive): ${e.message}")
                        }
                        if (consecutive >= Protocol.MAX_MALFORMED_VIDEO_FRAMES) {
                            throw ProtocolException("Video kadrlar davomli buzilgan.")
                        }
                        continue
                    }
                    malformedVideoFrames.set(0)
                    notifyListener { listener.onVideoFrame(video) }
                    continue
                }
                if (frame.type != Protocol.FRAME_JSON) {
                    throw ProtocolException("Noma'lum kadr turi.")
                }

                val message = parseJson(frame.payload)
                when (Messages.messageType(message)) {
                    Protocol.TYPE_PING -> {
                        // The timestamp is the PC's monotonic millisecond counter
                        // and is echoed back unchanged; it is never mixed with
                        // this device's wall clock.
                        sendJson(writer, Messages.pong(message.optLong("timestamp", 0L)))
                    }
                    Protocol.TYPE_DISCONNECT -> {
                        endReason = SessionEndReason.PEER_DISCONNECT
                        endDetail = message.optString("reason").ifBlank { null }
                        break
                    }
                    Protocol.TYPE_ERROR -> {
                        endReason = SessionEndReason.PEER_ERROR
                        endDetail = message.optString("message").ifBlank { null }
                        break
                    }
                    else -> {
                        // The PC must not send input; unknown controls are ignored
                        // rather than treated as trusted input or as a failure.
                    }
                }
            }

            if (endReason == SessionEndReason.TRANSPORT_ERROR && localEndReason != null) {
                endReason = localEndReason!!
            }
        } catch (e: SocketTimeoutException) {
            endReason = SessionEndReason.PEER_TIMEOUT
            endDetail = null
        } catch (e: ProtocolException) {
            endReason = SessionEndReason.PROTOCOL_ERROR
            endDetail = e.message
        } catch (e: Exception) {
            endReason = localEndReason ?: SessionEndReason.TRANSPORT_ERROR
            endDetail = e.message
        } finally {
            localEndReason = null
            activeWriter = null
            activeSessionId = null
            activePcName = null
            val active = activeSocket
            activeSocket = null
            closeQuietly(active)
            closeQuietly(socket)
            if (gateHeld) {
                sessionGate.close()
            }
            Log.i(
                TAG,
                "connection closed: reason=${endReason.name} sessionStarted=$sessionStarted " +
                    "detail=${endDetail ?: "-"} inputFails=${inputFailures.get()}"
            )
            if (sessionStarted) {
                notifyListener { listener.onSessionEnded(endReason, endDetail) }
            } else if (pairApproved) {
                // Approved, but the session never became ready (PC vanished or
                // the start handshake failed). The UI still has to leave the
                // "approved" state, so the teardown is reported as well.
                notifyListener { listener.onSessionEnded(endReason, endDetail) }
            }
            pairing.invalidate()
        }
    }

    private fun sendPairResult(
        writer: FrameWriter,
        accepted: Boolean,
        reason: String? = null,
        sessionId: String? = null,
        sessionToken: String? = null
    ) {
        val result = Messages.pairResult(
            accepted = accepted,
            reason = reason,
            sessionId = sessionId,
            sessionToken = sessionToken,
            monitorName = monitorName
        )
        sendJson(writer, result)
    }

    private fun sendJson(writer: FrameWriter, message: JSONObject) {
        synchronized(writeLock) {
            writer.writeJson(message)
        }
    }

    /**
     * Application callbacks run inside a guard: a UI/decoder/statistics failure
     * is contained here and can never close a healthy streaming session.
     */
    private inline fun notifyListener(block: () -> Unit) {
        try {
            block()
        } catch (_: Throwable) {
            // Deliberately swallowed: transport integrity outranks callbacks.
        }
    }

    private fun closeQuietly(closeable: java.io.Closeable?) {
        try {
            closeable?.close()
        } catch (_: Exception) {
        }
    }
}
