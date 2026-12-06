package uz.openinteractive.share.net

import java.io.ByteArrayOutputStream
import java.math.BigInteger
import java.util.Date
import java.util.Locale
import java.util.TimeZone
import java.text.SimpleDateFormat

/** Minimal ASN.1 DER encoder used only to build the monitor's self-signed certificate. */
internal object Der {
    fun tlv(tag: Int, content: ByteArray): ByteArray {
        val out = ByteArrayOutputStream()
        out.write(tag)
        writeLength(out, content.size)
        out.write(content)
        return out.toByteArray()
    }

    fun sequence(vararg parts: ByteArray): ByteArray = tlv(0x30, concat(*parts))
    fun set(vararg parts: ByteArray): ByteArray = tlv(0x31, concat(*parts))
    fun integer(value: Int): ByteArray = integer(BigInteger.valueOf(value.toLong()))
    fun integer(value: BigInteger): ByteArray = tlv(0x02, value.toByteArray())
    fun boolean(value: Boolean): ByteArray = tlv(0x01, byteArrayOf(if (value) 0xFF.toByte() else 0x00))
    fun utf8(value: String): ByteArray = tlv(0x0C, value.toByteArray(Charsets.UTF_8))
    fun ia5(value: String): ByteArray = tlv(0x16, value.toByteArray(Charsets.US_ASCII))
    fun octetString(value: ByteArray): ByteArray = tlv(0x04, value)

    fun bitString(value: ByteArray, unusedBits: Int = 0): ByteArray {
        val content = ByteArray(value.size + 1)
        content[0] = unusedBits.toByte()
        value.copyInto(content, 1)
        return tlv(0x03, content)
    }

    fun utcTime(date: Date): ByteArray {
        val format = SimpleDateFormat("yyMMddHHmmss'Z'", Locale.US)
        format.timeZone = TimeZone.getTimeZone("UTC")
        return tlv(0x17, format.format(date).toByteArray(Charsets.US_ASCII))
    }

    fun explicit(tagNumber: Int, content: ByteArray): ByteArray = tlv(0xA0 or tagNumber, content)
    fun contextPrimitive(tagNumber: Int, content: ByteArray): ByteArray = tlv(0x80 or tagNumber, content)

    fun oid(dotted: String): ByteArray {
        val parts = dotted.split('.').map { it.toLong() }
        require(parts.size >= 2 && parts[0] in 0..2 && parts[1] in 0..39) { "Invalid OID: $dotted" }
        val out = ByteArrayOutputStream()
        encodeBase128(out, parts[0] * 40 + parts[1])
        for (index in 2 until parts.size) {
            encodeBase128(out, parts[index])
        }
        return tlv(0x06, out.toByteArray())
    }

    fun concat(vararg parts: ByteArray): ByteArray {
        val out = ByteArrayOutputStream()
        for (part in parts) {
            out.write(part)
        }
        return out.toByteArray()
    }

    private fun encodeBase128(out: ByteArrayOutputStream, value: Long) {
        require(value >= 0)
        if (value == 0L) {
            out.write(0)
            return
        }
        val bytes = ArrayList<Int>()
        var current = value
        while (current > 0) {
            bytes.add((current and 0x7F).toInt())
            current = current shr 7
        }
        for (index in bytes.indices.reversed()) {
            var b = bytes[index]
            if (index != 0) {
                b = b or 0x80
            }
            out.write(b)
        }
    }

    private fun writeLength(out: ByteArrayOutputStream, length: Int) {
        if (length < 0x80) {
            out.write(length)
            return
        }
        val bytes = ArrayList<Int>()
        var value = length
        while (value > 0) {
            bytes.add(value and 0xFF)
            value = value shr 8
        }
        out.write(0x80 or bytes.size)
        for (index in bytes.indices.reversed()) {
            out.write(bytes[index])
        }
    }
}
