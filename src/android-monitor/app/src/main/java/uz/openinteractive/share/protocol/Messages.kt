package uz.openinteractive.share.protocol

import org.json.JSONObject

data class PairRequest(
    val protocolVersion: Int,
    val code: String,
    val pcName: String,
    val pcId: String,
    val clientNonce: String
)

data class SessionStart(
    val sessionId: String,
    val sessionToken: String,
    val width: Int,
    val height: Int,
    val fpsCap: Int
)

object Messages {
    fun pairResult(
        accepted: Boolean,
        reason: String? = null,
        sessionId: String? = null,
        sessionToken: String? = null,
        monitorName: String? = null
    ): JSONObject = JSONObject().apply {
        put("type", Protocol.TYPE_PAIR_RESULT)
        put("accepted", accepted)
        put("protocolVersion", Protocol.VERSION)
        reason?.let { put("reason", it) }
        sessionId?.let { put("sessionId", it) }
        sessionToken?.let { put("sessionToken", it) }
        monitorName?.let { put("monitorName", it) }
    }

    fun sessionReady(sessionId: String): JSONObject = JSONObject().apply {
        put("type", Protocol.TYPE_SESSION_READY)
        put("sessionId", sessionId)
    }

    fun input(
        sessionId: String,
        seq: Long,
        action: String,
        x: Double,
        y: Double,
        deltaX: Int = 0,
        deltaY: Int = 0
    ): JSONObject = JSONObject().apply {
        put("type", Protocol.TYPE_INPUT)
        put("sessionId", sessionId)
        put("seq", seq)
        put("action", action)
        put("x", x)
        put("y", y)
        put("deltaX", deltaX)
        put("deltaY", deltaY)
    }

    fun pong(timestamp: Long): JSONObject = JSONObject().apply {
        put("type", Protocol.TYPE_PONG)
        put("timestamp", timestamp)
    }

    fun disconnect(sessionId: String?, reason: String): JSONObject = JSONObject().apply {
        put("type", Protocol.TYPE_DISCONNECT)
        sessionId?.let { put("sessionId", it) }
        put("reason", reason)
    }

    fun error(code: String, message: String): JSONObject = JSONObject().apply {
        put("type", Protocol.TYPE_ERROR)
        put("code", code)
        put("message", message)
    }

    fun discoveryResponse(
        name: String,
        model: String,
        port: Int,
        nonce: String,
        fingerprint: String
    ): JSONObject = JSONObject().apply {
        put("type", Protocol.TYPE_DISCOVERY_RESPONSE)
        put("version", Protocol.VERSION)
        put("name", name)
        put("model", model)
        put("port", port)
        put("nonce", nonce)
        put("tlsFingerprint", fingerprint)
    }

    fun parsePairRequest(json: JSONObject): PairRequest {
        if (json.optString("type") != Protocol.TYPE_PAIR_REQUEST) {
            throw ProtocolException("pair.request kutilgan edi.")
        }
        return PairRequest(
            protocolVersion = json.optInt("protocolVersion", -1),
            code = json.optString("code", ""),
            pcName = json.optString("pcName", ""),
            pcId = json.optString("pcId", ""),
            clientNonce = json.optString("clientNonce", "")
        )
    }

    fun parseSessionStart(json: JSONObject): SessionStart {
        if (json.optString("type") != Protocol.TYPE_SESSION_START) {
            throw ProtocolException("session.start kutilgan edi.")
        }
        return SessionStart(
            sessionId = json.optString("sessionId", ""),
            sessionToken = json.optString("sessionToken", ""),
            width = json.optInt("width", 0),
            height = json.optInt("height", 0),
            fpsCap = json.optInt("fpsCap", 0)
        )
    }

    fun messageType(json: JSONObject): String = json.optString("type", "")
}
