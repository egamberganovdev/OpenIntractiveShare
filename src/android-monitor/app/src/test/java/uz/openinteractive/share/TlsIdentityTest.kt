package uz.openinteractive.share

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.ByteArrayInputStream
import java.io.ByteArrayOutputStream
import java.io.DataInputStream
import java.io.DataOutputStream
import java.io.EOFException
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.security.cert.CertificateFactory
import uz.openinteractive.share.net.TlsIdentity
import uz.openinteractive.share.protocol.FrameReader
import uz.openinteractive.share.protocol.Protocol
import uz.openinteractive.share.protocol.ProtocolException
import uz.openinteractive.share.protocol.VideoFrameCodec

class TlsIdentityTest {
    @Test
    fun certificateIsValidAndSigned() {
        val identity = TlsIdentity.create()
        val cert = CertificateFactory.getInstance("X.509")
            .generateCertificate(ByteArrayInputStream(identity.certificate.encoded))
        assertNotNull(cert)
        cert.verify(identity.certificate.publicKey)
        assertTrue(identity.certificate.subjectX500Principal.name.contains("Open Interactive Share Monitor"))
        assertTrue(identity.fingerprint.length == 64)
        assertTrue(identity.fingerprint.all { it in '0'..'9' || it in 'A'..'F' })
        assertEquals(identity.fingerprint, identity.fingerprint.uppercase())
    }

    @Test
    fun protocolFramesRoundTripAndRejectTruncation() {
        val text = "{\"type\":\"ping\",\"timestamp\":1}".toByteArray()
        val buffer = ByteArrayOutputStream()
        DataOutputStream(buffer).use { out ->
            out.writeInt(text.size + 1)
            out.writeByte(Protocol.FRAME_JSON)
            out.write(text)
        }

        val reader = FrameReader(DataInputStream(ByteArrayInputStream(buffer.toByteArray())))
        val frame = reader.readFrame()
        assertNotNull(frame)
        assertEquals(Protocol.FRAME_JSON, frame!!.type)
        assertEquals(text.size, frame.payload.size)

        val truncated = FrameReader(DataInputStream(ByteArrayInputStream(buffer.toByteArray().copyOf(7))))
        var threw = false
        try {
            truncated.readFrame()
        } catch (_: ProtocolException) {
            threw = true
        }
        assertTrue(threw)
    }

    @Test
    fun videoFrameHeaderIsParsed() {
        val jpeg = byteArrayOf(0xFF.toByte(), 0xD8.toByte(), 1, 2, 3, 0xFF.toByte(), 0xD9.toByte())
        val header = ByteBuffer.allocate(17).order(ByteOrder.BIG_ENDIAN)
            .putInt(12)
            .putLong(55L)
            .putShort(640)
            .putShort(360)
            .put(60)
            .array()
        val payload = header + jpeg
        val frame = VideoFrameCodec.parse(payload)
        assertEquals(12, frame.frameId)
        assertEquals(640, frame.width)
        assertEquals(360, frame.height)
        assertEquals(60, frame.quality)
        assertEquals(jpeg.size, frame.jpegLength)
        assertEquals(17, frame.jpegOffset)
        assertEquals(jpeg.toList(), frame.copyJpeg().toList())
    }

    @Test(expected = ProtocolException::class)
    fun oversizedFrameIsRejected() {
        val bytes = ByteBuffer.allocate(4).putInt(Int.MAX_VALUE).array()
        val reader = FrameReader(DataInputStream(ByteArrayInputStream(bytes)))
        reader.readFrame()
    }
}
