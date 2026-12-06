package uz.openinteractive.share.protocol

import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.EOFException
import java.io.IOException
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.charset.StandardCharsets
import org.json.JSONException
import org.json.JSONObject

object Protocol {
    const val VERSION = 1
    const val TLS_PORT = 47821
    const val DISCOVERY_PORT = 47820

    const val PAIRING_CODE_TTL_MS = 120_000L
    const val PAIRING_MAX_ATTEMPTS = 5
    const val PAIRING_LOCKOUT_MS = 30_000L
    const val APPROVAL_TIMEOUT_MS = 90_000L

    /**
     * Time allowed for the pair.result → session.start exchange on the monitor
     * side (the PC waits with the same budget; see PROTOCOL.md).
     */
    const val SESSION_START_TIMEOUT_MS = 30_000

    const val MAX_CONTROL_BYTES = 64 * 1024
    const val MAX_VIDEO_BYTES = 8 * 1024 * 1024
    const val MAX_FRAME_DIMENSION = 7680
    const val MOUSE_WHEEL_NOTCH = 120
    const val HEARTBEAT_TIMEOUT_MS = 20_000

    /**
     * Consecutive malformed video frames tolerated before the session is closed.
     * A single corrupt frame must never end an active screen-sharing session.
     */
    const val MAX_MALFORMED_VIDEO_FRAMES = 12

    const val FRAME_VIDEO = 1
    const val FRAME_JSON = 2

    const val TYPE_PAIR_REQUEST = "pair.request"
    const val TYPE_PAIR_RESULT = "pair.result"
    const val TYPE_SESSION_START = "session.start"
    const val TYPE_SESSION_READY = "session.ready"
    const val TYPE_INPUT = "input"
    const val TYPE_PING = "ping"
    const val TYPE_PONG = "pong"
    const val TYPE_DISCONNECT = "disconnect"
    const val TYPE_ERROR = "error"
    const val TYPE_DISCOVERY_REQUEST = "discovery.request"
    const val TYPE_DISCOVERY_RESPONSE = "discovery.response"

    const val ACTION_CLICK = "click"
    const val ACTION_DOWN = "down"
    const val ACTION_MOVE = "move"
    const val ACTION_UP = "up"
    const val ACTION_RIGHT_CLICK = "rightclick"
    const val ACTION_SCROLL = "scroll"
    const val ACTION_CANCEL = "cancel"
}

class ProtocolException(message: String) : IOException(message)

object InputActions {
    const val CLICK = Protocol.ACTION_CLICK
    const val DOWN = Protocol.ACTION_DOWN
    const val MOVE = Protocol.ACTION_MOVE
    const val UP = Protocol.ACTION_UP
    const val RIGHT_CLICK = Protocol.ACTION_RIGHT_CLICK
    const val SCROLL = Protocol.ACTION_SCROLL
    const val CANCEL = Protocol.ACTION_CANCEL

    val ALL: Set<String> = setOf(CLICK, DOWN, MOVE, UP, RIGHT_CLICK, SCROLL, CANCEL)
}

data class WireFrame(val type: Int, val payload: ByteArray)

class FrameReader(private val input: DataInputStream) {
    fun readFrame(): WireFrame? {
        val first = try {
            input.read()
        } catch (e: IOException) {
            throw ProtocolException("Kadr sarlavhasini o‘qish xatosi: ${e.message}")
        }

        if (first == -1) {
            return null
        }

        val lengthBytes = ByteArray(4)
        lengthBytes[0] = first.toByte()
        try {
            input.readFully(lengthBytes, 1, 3)
        } catch (e: EOFException) {
            throw ProtocolException("Kadr uzunligi chala keldi.")
        }

        val totalLength = ByteBuffer.wrap(lengthBytes).order(ByteOrder.BIG_ENDIAN).int
        if (totalLength < 2 || totalLength > Protocol.MAX_VIDEO_BYTES + 1) {
            throw ProtocolException("Noto‘g‘ri kadr uzunligi: $totalLength")
        }

        val type = try {
            input.readUnsignedByte()
        } catch (e: EOFException) {
            throw ProtocolException("Kadr turi chala keldi.")
        }

        val payloadLength = totalLength - 1
        val maxPayload = when (type) {
            Protocol.FRAME_VIDEO -> Protocol.MAX_VIDEO_BYTES
            Protocol.FRAME_JSON -> Protocol.MAX_CONTROL_BYTES
            else -> throw ProtocolException("Noma’lum kadr turi: $type")
        }
        if (payloadLength <= 0 || payloadLength > maxPayload) {
            throw ProtocolException("Kadr hajmi ruxsat etilgan chegaradan tashqarida.")
        }

        val payload = ByteArray(payloadLength)
        try {
            input.readFully(payload)
        } catch (e: EOFException) {
            throw ProtocolException("Kadr chala keldi.")
        }

        return WireFrame(type, payload)
    }
}

class FrameWriter(private val output: DataOutputStream) {
    @Synchronized
    fun writeJson(message: JSONObject) {
        val bytes = message.toString().toByteArray(StandardCharsets.UTF_8)
        if (bytes.isEmpty() || bytes.size > Protocol.MAX_CONTROL_BYTES) {
            throw ProtocolException("JSON xabar hajmi noto‘g‘ri.")
        }
        writeFrame(Protocol.FRAME_JSON, bytes)
    }

    @Synchronized
    fun writeFrame(type: Int, payload: ByteArray) {
        if (payload.isEmpty()) {
            throw ProtocolException("Bo‘sh kadr yuborilmaydi.")
        }
        output.writeInt(payload.size + 1)
        output.writeByte(type)
        output.write(payload)
        output.flush()
    }
}

fun parseJson(payload: ByteArray): JSONObject {
    if (payload.isEmpty() || payload.size > Protocol.MAX_CONTROL_BYTES) {
        throw ProtocolException("JSON xabar hajmi noto‘g‘ri.")
    }
    return try {
        JSONObject(String(payload, StandardCharsets.UTF_8))
    } catch (e: JSONException) {
        throw ProtocolException("Buzilgan JSON xabar.")
    }
}

/**
 * One received video frame. The JPEG stays inside the received payload buffer
 * and is addressed by offset, so parsing a frame performs no copy at all;
 * `BitmapFactory.decodeByteArray` accepts the offset directly.
 */
class VideoFrame(
    val payload: ByteArray,
    val jpegOffset: Int,
    val jpegLength: Int,
    val width: Int,
    val height: Int,
    val quality: Int,
    val frameId: Int,
    val timestampMs: Long
) {
    val jpegSize: Int get() = jpegLength

    /** Copies the JPEG out of the payload; diagnostics and tests only. */
    fun copyJpeg(): ByteArray = payload.copyOfRange(jpegOffset, jpegOffset + jpegLength)
}

object VideoFrameCodec {
    private const val HEADER_SIZE = 17

    fun parse(payload: ByteArray): VideoFrame {
        if (payload.size <= HEADER_SIZE) {
            throw ProtocolException("Video kadr juda qisqa.")
        }
        val buffer = ByteBuffer.wrap(payload).order(ByteOrder.BIG_ENDIAN)
        val frameId = buffer.int
        val timestamp = buffer.long
        val width = buffer.short.toInt() and 0xFFFF
        val height = buffer.short.toInt() and 0xFFFF
        val quality = buffer.get().toInt() and 0xFF
        val jpegLength = payload.size - HEADER_SIZE
        if (width !in 1..Protocol.MAX_FRAME_DIMENSION || height !in 1..Protocol.MAX_FRAME_DIMENSION) {
            throw ProtocolException("Video o‘lchami noto‘g‘ri: ${width}x$height")
        }
        if (quality !in 1..100) {
            throw ProtocolException("JPEG sifati noto‘g‘ri: $quality")
        }
        if (jpegLength <= 0 || jpegLength > Protocol.MAX_VIDEO_BYTES - HEADER_SIZE) {
            throw ProtocolException("JPEG hajmi noto‘g‘ri: $jpegLength")
        }
        return VideoFrame(payload, HEADER_SIZE, jpegLength, width, height, quality, frameId, timestamp)
    }
}
