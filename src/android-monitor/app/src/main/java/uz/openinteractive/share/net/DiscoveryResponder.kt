package uz.openinteractive.share.net

import android.os.Build
import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.InetSocketAddress
import java.net.SocketTimeoutException
import java.nio.charset.StandardCharsets
import org.json.JSONObject
import uz.openinteractive.share.protocol.DiscoveryState
import uz.openinteractive.share.protocol.Messages
import uz.openinteractive.share.protocol.Protocol

/**
 * Stateless LAN discovery responder. It is deliberately unauthenticated: the
 * response only advertises a name/port/fingerprint, never screen content or a
 * pairing code. Pairing still requires the code plus explicit approval.
 */
class DiscoveryResponder(
    private val monitorName: String,
    private val model: String,
    private val fingerprint: String,
    private val serverPort: Int = Protocol.TLS_PORT,
    /** Reports discovery problems as data; the UI owns the wording. */
    private val onState: (DiscoveryState, String?) -> Unit = { _, _ -> }
) {
    @Volatile
    private var running = false

    @Volatile
    private var socket: DatagramSocket? = null

    private var thread: Thread? = null

    fun start() {
        if (running) {
            return
        }
        running = true
        thread = Thread({ runLoop() }, "ois-discovery").apply {
            isDaemon = true
            start()
        }
    }

    fun stop() {
        running = false
        try {
            socket?.close()
        } catch (_: Exception) {
        }
        socket = null
        thread?.interrupt()
        thread = null
    }

    private fun runLoop() {
        var reportedError = false
        while (running) {
            var datagram: DatagramSocket? = null
            try {
                datagram = DatagramSocket(null).apply {
                    reuseAddress = true
                    broadcast = true
                    bind(InetSocketAddress(Protocol.DISCOVERY_PORT))
                    soTimeout = 1500
                }
                socket = datagram
                reportedError = false
                onState(DiscoveryState.LISTENING, Protocol.DISCOVERY_PORT.toString())

                val buffer = ByteArray(2048)
                while (running) {
                    val packet = DatagramPacket(buffer, buffer.size)
                    try {
                        datagram.receive(packet)
                    } catch (_: SocketTimeoutException) {
                        continue
                    }

                    handlePacket(datagram, packet)
                }
            } catch (e: Exception) {
                if (running && !reportedError) {
                    reportedError = true
                    onState(DiscoveryState.ERROR, e.message)
                }
                try {
                    Thread.sleep(2000)
                } catch (_: InterruptedException) {
                    return
                }
            } finally {
                try {
                    datagram?.close()
                } catch (_: Exception) {
                }
                if (socket === datagram) {
                    socket = null
                }
            }
        }
    }

    private fun handlePacket(socket: DatagramSocket, packet: DatagramPacket) {
        try {
            val text = String(packet.data, packet.offset, packet.length, StandardCharsets.UTF_8)
            val request = JSONObject(text)
            if (request.optString("type") != Protocol.TYPE_DISCOVERY_REQUEST ||
                request.optInt("version", -1) != Protocol.VERSION
            ) {
                return
            }

            val response = Messages.discoveryResponse(
                name = monitorName,
                model = model,
                port = serverPort,
                nonce = request.optString("nonce", ""),
                fingerprint = fingerprint
            )
            val bytes = response.toString().toByteArray(StandardCharsets.UTF_8)
            if (bytes.size > 1400) {
                return
            }
            socket.send(DatagramPacket(bytes, bytes.size, packet.address, packet.port))
        } catch (_: Exception) {
            // Ignore malformed discovery probes; no session state is touched.
        }
    }

    companion object {
        fun defaultName(): String {
            val manufacturer = Build.MANUFACTURER?.trim().orEmpty()
            val model = Build.MODEL?.trim().orEmpty()
            return when {
                manufacturer.isEmpty() -> model.ifEmpty { "Android Monitor" }
                model.isEmpty() -> manufacturer
                model.lowercase().startsWith(manufacturer.lowercase()) -> model
                else -> "$manufacturer $model"
            }
        }

        fun modelName(): String = Build.MODEL?.trim().orEmpty().ifEmpty { "Android" }
    }
}
