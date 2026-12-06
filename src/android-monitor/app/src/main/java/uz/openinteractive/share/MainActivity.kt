package uz.openinteractive.share

import android.content.Context
import android.content.pm.ActivityInfo
import android.graphics.Bitmap
import android.net.ConnectivityManager
import android.net.NetworkCapabilities
import android.net.wifi.WifiManager
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.os.SystemClock
import android.util.Log
import android.view.View
import android.view.WindowManager
import android.widget.Button
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import androidx.activity.OnBackPressedCallback
import androidx.appcompat.app.AppCompatActivity
import androidx.core.content.ContextCompat
import androidx.core.view.WindowCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowInsetsControllerCompat
import java.net.Inet4Address
import java.net.NetworkInterface
import java.util.Collections
import java.util.Locale
import uz.openinteractive.share.net.DiscoveryResponder
import uz.openinteractive.share.protocol.DiscoveryState
import uz.openinteractive.share.protocol.Protocol
import uz.openinteractive.share.protocol.ServerState
import uz.openinteractive.share.protocol.SessionEndReason
import uz.openinteractive.share.protocol.VideoFrame
import uz.openinteractive.share.session.MonitorSessionController
import uz.openinteractive.share.session.MonitorState
import uz.openinteractive.share.ui.VideoStreamDecoder
import uz.openinteractive.share.ui.VideoTouchView

/**
 * Monitor presentation layer: renders connection state and session statistics
 * and forwards user intent. All connection decisions live in
 * [MonitorSessionController], all decoding in [VideoStreamDecoder]; this class
 * owns neither sockets nor threads beyond the UI ticker.
 */
class MainActivity : AppCompatActivity(), MonitorSessionController.Listener, VideoStreamDecoder.Listener {

    private lateinit var controller: MonitorSessionController
    private lateinit var decoder: VideoStreamDecoder

    private lateinit var idleScroll: ScrollView
    private lateinit var streamPanel: View
    private lateinit var approvalOverlay: View
    private lateinit var pairingCode: TextView
    private lateinit var countdown: TextView
    private lateinit var inlineStatus: TextView
    private lateinit var networkStatus: TextView
    private lateinit var deviceInfo: TextView
    private lateinit var approvalMessage: TextView
    private lateinit var streamStatus: TextView
    private lateinit var streamDiagnostics: TextView
    private lateinit var videoView: VideoTouchView

    private val handler = Handler(Looper.getMainLooper())

    private var destroyed = false
    private var lastCode = ""
    private var tlsProtocol = ""
    private var tlsCipher = ""
    private var lastVideoWidth = 0
    private var lastVideoHeight = 0
    private var lastStatsAt = 0L
    private var lastTouchErrorAt = 0L
    private var lastDecodedFrames = 0L
    private var lastReceivedBytes = 0L
    private var frameAgeMs = -1L
    private var renderDelayMs = -1L
    private var multicastLock: WifiManager.MulticastLock? = null

    private companion object {
        const val STATS_TAG = "OIS-Stats"
    }

    private val codeTicker = object : Runnable {
        override fun run() {
            if (destroyed) {
                return
            }
            refreshCodeUi()
            handler.postDelayed(this, 500)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        setContentView(R.layout.activity_main)
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)

        bindViews()

        decoder = VideoStreamDecoder(handler, this)

        controller = MonitorSessionController(
            context = applicationContext,
            listener = this,
            monitorName = DiscoveryResponder.defaultName(),
            modelName = DiscoveryResponder.modelName()
        )

        deviceInfo.text = getString(
            R.string.device_info,
            DiscoveryResponder.defaultName(),
            android.os.Build.VERSION.RELEASE
        )

        videoView.listener = object : VideoTouchView.Listener {
            override fun onTouchAction(
                action: String,
                x: Double,
                y: Double,
                deltaX: Int,
                deltaY: Int
            ): Boolean {
                val sent = controller.sendSensorAction(action, x, y, deltaX, deltaY)
                if (!sent) {
                    showTouchError()
                }
                return sent
            }
        }

        findViewById<Button>(R.id.refreshCodeButton).setOnClickListener {
            controller.pairing.forceNew()
            refreshCodeUi()
        }
        findViewById<Button>(R.id.disconnectButton).setOnClickListener {
            inlineStatus.text = getString(R.string.back_to_pairing)
            controller.requestDisconnect()
        }
        findViewById<Button>(R.id.rightClickButton).setOnClickListener {
            if (controller.isStreaming && !videoView.sendRightClickAtLastPoint()) {
                showTouchError()
            }
        }
        findViewById<Button>(R.id.acceptButton).setOnClickListener {
            inlineStatus.text = getString(R.string.pairing_accepted)
            controller.acceptPendingApproval()
        }
        findViewById<Button>(R.id.rejectButton).setOnClickListener { controller.rejectPending("rejected") }

        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                when {
                    controller.isAwaitingApproval -> controller.rejectPending("rejected")
                    controller.currentState != MonitorState.IDLE -> {
                        inlineStatus.text = getString(R.string.back_to_pairing)
                        controller.requestDisconnect()
                    }
                    else -> {
                        isEnabled = false
                        onBackPressedDispatcher.onBackPressed()
                    }
                }
            }
        })

        acquireMulticastLock()
        updateNetworkUi()
        refreshCodeUi()
        controller.start()
        handler.post(codeTicker)
    }

    override fun onResume() {
        super.onResume()
        updateNetworkUi()
    }

    override fun onDestroy() {
        destroyed = true
        handler.removeCallbacksAndMessages(null)
        controller.stop()
        decoder.close()
        releaseMulticastLock()
        super.onDestroy()
    }

    // ---- MonitorSessionController.Listener ----------------------------------

    override fun onDiscoveryState(state: DiscoveryState, detail: String?) {
        if (controller.isStreaming || controller.isAwaitingApproval) {
            return
        }
        inlineStatus.text = when (state) {
            DiscoveryState.LISTENING -> getString(
                R.string.discovery_listening,
                detail ?: Protocol.DISCOVERY_PORT.toString()
            )
            DiscoveryState.ERROR -> getString(
                R.string.discovery_error,
                detail ?: getString(R.string.unknown_value)
            )
        }
    }

    override fun onServerState(state: ServerState, detail: String?) {
        if (controller.isStreaming || controller.isAwaitingApproval) {
            return
        }
        if (inlineStatus.text != getString(R.string.pairing_waiting)) {
            return
        }
        inlineStatus.text = when (state) {
            ServerState.LISTENING -> getString(
                R.string.server_listening,
                detail ?: Protocol.TLS_PORT.toString()
            )
            ServerState.START_FAILED -> getString(
                R.string.server_start_failed,
                detail ?: getString(R.string.unknown_value)
            )
            ServerState.ACCEPT_ERROR -> getString(
                R.string.server_accept_error,
                detail ?: getString(R.string.unknown_value)
            )
        }
    }

    override fun onApprovalRequest(pcName: String) {
        approvalMessage.text = getString(R.string.approval_message, pcName)
        approvalOverlay.visibility = View.VISIBLE
        inlineStatus.text = getString(R.string.pairing_incoming)
    }

    override fun onApprovalClosed() {
        approvalOverlay.visibility = View.GONE
    }

    override fun onPairRejected(reason: String) {
        inlineStatus.text = describePairRejection(reason)
        refreshCodeUi()
    }

    override fun onStreamingStarted(pcName: String, tlsVersion: String, cipherSuite: String) {
        tlsProtocol = tlsVersion
        tlsCipher = cipherSuite
        lastVideoWidth = 0
        lastVideoHeight = 0
        lastStatsAt = SystemClock.elapsedRealtime()
        lastDecodedFrames = 0
        lastReceivedBytes = 0
        decoder.reset()
        idleScroll.visibility = View.GONE
        streamPanel.visibility = View.VISIBLE
        streamStatus.text = getString(R.string.streaming_status, pcName)
        streamDiagnostics.text = getString(R.string.diagnostics_waiting)
        applyStreamingWindowMode(true)
    }

    override fun onSessionClosed(reason: SessionEndReason, detail: String?, wasStreaming: Boolean) {
        decoder.reset()
        videoView.clearFrame()
        streamPanel.visibility = View.GONE
        idleScroll.visibility = View.VISIBLE
        applyStreamingWindowMode(false)
        refreshCodeUi()
        tlsProtocol = ""
        tlsCipher = ""
        lastStatsAt = 0L

        val message = describeSessionEnd(reason, detail)
        inlineStatus.text = message
        if (wasStreaming || reason.isError) {
            Toast.makeText(this, message, Toast.LENGTH_LONG).show()
        }
    }

    override fun onVideoFrame(frame: VideoFrame) {
        if (destroyed) {
            return
        }
        lastVideoWidth = frame.width
        lastVideoHeight = frame.height
        decoder.offer(frame)
    }

    // ---- VideoStreamDecoder.Listener ---------------------------------------

    override fun onFrameDecoded(
        bitmap: Bitmap,
        frame: VideoFrame,
        arrivedAtMs: Long,
        transportAgeMs: Long
    ) {
        if (destroyed || !controller.isStreaming) {
            if (!bitmap.isRecycled) {
                bitmap.recycle()
            }
            return
        }

        // Monitor-side pipeline delay (queue + decode + main-thread wait) with a
        // single clock, and the PC-to-monitor part of the frame age.
        renderDelayMs = (SystemClock.elapsedRealtime() - arrivedAtMs).coerceIn(0L, 60_000L)
        frameAgeMs = transportAgeMs

        videoView.setFrame(bitmap)
        updateStatistics()
    }

    override fun onFrameDropped(reason: String) {
        if (destroyed) {
            return
        }
        updateStatistics()
    }

    // ---- UI helpers ---------------------------------------------------------

    private fun bindViews() {
        idleScroll = findViewById(R.id.idleScroll)
        streamPanel = findViewById(R.id.streamPanel)
        approvalOverlay = findViewById(R.id.approvalOverlay)
        pairingCode = findViewById(R.id.pairingCode)
        countdown = findViewById(R.id.countdown)
        inlineStatus = findViewById(R.id.inlineStatus)
        networkStatus = findViewById(R.id.networkStatus)
        deviceInfo = findViewById(R.id.deviceInfo)
        approvalMessage = findViewById(R.id.approvalMessage)
        streamStatus = findViewById(R.id.streamStatus)
        streamDiagnostics = findViewById(R.id.streamDiagnostics)
        videoView = findViewById(R.id.videoView)
    }

    private fun describePairRejection(reason: String): String = when (reason) {
        "busy" -> getString(R.string.pair_rejected_busy)
        "too_many_attempts" -> getString(R.string.pair_rejected_attempts)
        "approval_timeout" -> getString(R.string.pair_rejected_timeout)
        "rejected" -> getString(R.string.pairing_rejected)
        "protocol_mismatch" -> getString(R.string.pair_rejected_protocol)
        "invalid_request" -> getString(R.string.pair_rejected_request)
        else -> getString(R.string.pairing_failed)
    }

    private fun describeSessionEnd(reason: SessionEndReason, detail: String?): String {
        val base = when (reason) {
            SessionEndReason.USER_DISCONNECT -> getString(R.string.session_end_user)
            SessionEndReason.PEER_DISCONNECT -> getString(R.string.session_end_peer)
            SessionEndReason.PEER_TIMEOUT -> getString(R.string.session_end_timeout)
            SessionEndReason.PROTOCOL_ERROR -> getString(
                R.string.session_end_protocol,
                detail ?: getString(R.string.unknown_value)
            )
            SessionEndReason.TRANSPORT_ERROR -> getString(
                R.string.session_end_transport,
                detail ?: getString(R.string.unknown_value)
            )
            SessionEndReason.PEER_ERROR -> getString(
                R.string.session_end_peer_error,
                detail ?: getString(R.string.unknown_value)
            )
            SessionEndReason.APP_CLOSED -> getString(R.string.session_end_app_closed)
        }
        return base
    }

    private fun refreshCodeUi() {
        val now = System.currentTimeMillis()
        val code = controller.pairing.currentCode(now)
        if (code != lastCode) {
            lastCode = code
            pairingCode.text = code
        }

        val lockedSeconds = controller.pairing.lockedSeconds(now)
        if (lockedSeconds > 0) {
            countdown.text = getString(R.string.code_locked, lockedSeconds)
            countdown.setTextColor(ContextCompat.getColor(this, R.color.warning))
        } else {
            val remaining = controller.pairing.remainingMs(now)
            val seconds = (remaining / 1000).coerceAtLeast(0)
            countdown.text = getString(
                R.string.code_expires,
                String.format(Locale.US, "%02d:%02d", seconds / 60, seconds % 60)
            )
            countdown.setTextColor(
                ContextCompat.getColor(
                    this,
                    if (remaining <= 20_000) R.color.warning else R.color.success
                )
            )
        }
    }

    private fun updateStatistics() {
        val now = SystemClock.elapsedRealtime()
        if (lastStatsAt == 0L) {
            lastStatsAt = now
            return
        }
        val elapsed = now - lastStatsAt
        if (elapsed < 1000) {
            return
        }

        val decodedFrames = decoder.decodedFrames
        val receivedBytes = decoder.receivedBytesTotal
        val frames = (decodedFrames - lastDecodedFrames).coerceAtLeast(0)
        val bytes = (receivedBytes - lastReceivedBytes).coerceAtLeast(0)
        lastDecodedFrames = decodedFrames
        lastReceivedBytes = receivedBytes

        val fps = frames * 1000.0 / elapsed
        val mbps = bytes * 8.0 / elapsed / 1000.0
        // One diagnostic line per statistics window (1 s) while streaming; it
        // carries no code, token or frame content and helps remote support.
        val statsLine = (
            "fps=%.1f mbps=%.1f size=%dx%d transportAgeMs=%d renderMs=%d received=%d replaced=%d " +
                "failed=%d badFrames=%d inputFails=%d protocol=%s"
            ).format(
            Locale.US,
            fps,
            mbps,
            lastVideoWidth,
            lastVideoHeight,
            frameAgeMs,
            renderDelayMs,
            decoder.receivedFrames,
            decoder.replacedFrames,
            decoder.failedDecodes,
            controller.malformedVideoFrames,
            controller.inputSendFailures,
            if (tlsProtocol.isBlank()) "?" else tlsProtocol
        )
        Log.i(STATS_TAG, statsLine)
        val fingerprint = controller.identity.fingerprint.take(16)
        streamDiagnostics.text = getString(

            R.string.diagnostics_format,
            fps,
            mbps,
            lastVideoWidth,
            lastVideoHeight,
            if (tlsProtocol.isBlank()) "?" else tlsProtocol,
            fingerprint,
            decoder.replacedFrames,
            frameAgeMs.coerceAtLeast(0),
            renderDelayMs.coerceAtLeast(0)
        )
        lastStatsAt = now
    }

    private fun showTouchError() {
        val now = SystemClock.elapsedRealtime()
        if (now - lastTouchErrorAt < 2500) {
            return
        }
        lastTouchErrorAt = now
        Toast.makeText(this, R.string.touch_send_failed, Toast.LENGTH_SHORT).show()
    }

    private fun updateNetworkUi() {
        val connectivity = getSystemService(ConnectivityManager::class.java)
        val network = connectivity?.activeNetwork
        val capabilities = connectivity?.getNetworkCapabilities(network)
        val lan = capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_WIFI) == true ||
            capabilities?.hasTransport(NetworkCapabilities.TRANSPORT_ETHERNET) == true
        val ip = localIpv4()
        if (lan && ip != null) {
            networkStatus.text = getString(R.string.network_wifi, ip, Protocol.TLS_PORT)
            networkStatus.setTextColor(ContextCompat.getColor(this, R.color.success))
        } else {
            networkStatus.text = getString(R.string.network_no_wifi)
            networkStatus.setTextColor(ContextCompat.getColor(this, R.color.warning))
        }
    }

    private fun localIpv4(): String? {
        try {
            val interfaces = Collections.list(NetworkInterface.getNetworkInterfaces())
            for (networkInterface in interfaces) {
                if (!networkInterface.isUp || networkInterface.isLoopback) {
                    continue
                }
                for (address in Collections.list(networkInterface.inetAddresses)) {
                    if (address is Inet4Address && !address.isLoopbackAddress) {
                        return address.hostAddress
                    }
                }
            }
        } catch (_: Exception) {
        }
        return null
    }

    private fun acquireMulticastLock() {
        try {
            val wifi = applicationContext.getSystemService(Context.WIFI_SERVICE) as? WifiManager
            multicastLock = wifi?.createMulticastLock("ois-discovery")?.apply {
                setReferenceCounted(false)
                acquire()
            }
        } catch (_: Exception) {
        }
    }

    private fun releaseMulticastLock() {
        try {
            multicastLock?.release()
        } catch (_: Exception) {
        }
        multicastLock = null
    }

    /**
     * Orientation/immersive changes are UI-only. On a panel with an unusual
     * display configuration they may be rejected, and that must never take the
     * whole application (and the streaming session) down with them.
     */
    private fun applyStreamingWindowMode(streaming: Boolean) {
        try {
            requestedOrientation = if (streaming) {
                ActivityInfo.SCREEN_ORIENTATION_SENSOR_LANDSCAPE
            } else {
                ActivityInfo.SCREEN_ORIENTATION_UNSPECIFIED
            }
        } catch (e: Exception) {
            Log.w(STATS_TAG, "orientation change rejected: ${e.message}")
        }

        try {
            if (streaming) enterImmersiveMode() else exitImmersiveMode()
        } catch (e: Exception) {
            Log.w(STATS_TAG, "window mode change rejected: ${e.message}")
        }
    }

    private fun enterImmersiveMode() {
        WindowCompat.setDecorFitsSystemWindows(window, false)
        val controller = WindowInsetsControllerCompat(window, window.decorView)
        controller.hide(WindowInsetsCompat.Type.systemBars())
        controller.systemBarsBehavior =
            WindowInsetsControllerCompat.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
    }

    private fun exitImmersiveMode() {
        val insets = WindowInsetsControllerCompat(window, window.decorView)
        insets.show(WindowInsetsCompat.Type.systemBars())
        WindowCompat.setDecorFitsSystemWindows(window, true)
    }

}
