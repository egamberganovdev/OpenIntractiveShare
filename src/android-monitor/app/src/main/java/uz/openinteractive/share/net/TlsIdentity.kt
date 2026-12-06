package uz.openinteractive.share.net

import java.io.ByteArrayInputStream
import java.math.BigInteger
import java.net.InetSocketAddress
import java.security.KeyPair
import java.security.KeyPairGenerator
import java.security.KeyStore
import java.security.MessageDigest
import java.security.SecureRandom
import java.security.Signature
import java.security.cert.CertificateFactory
import java.security.cert.X509Certificate
import java.security.spec.ECGenParameterSpec
import java.util.Calendar
import java.util.TimeZone
import javax.net.ssl.KeyManagerFactory
import javax.net.ssl.SSLContext
import javax.net.ssl.SSLServerSocket
import javax.net.ssl.SSLSocket

/**
 * Per-launch ECDSA P-256 identity with a minimal self-signed X.509 certificate.
 * The private key lives only in memory for the lifetime of the app process.
 */
class TlsIdentity private constructor(
    private val keyPair: KeyPair,
    val certificate: X509Certificate,
    val fingerprint: String
) {
    val sslContext: SSLContext = createContext(keyPair, certificate)

    fun createServerSocket(port: Int): SSLServerSocket {
        val socket = sslContext.serverSocketFactory.createServerSocket() as SSLServerSocket
        socket.reuseAddress = true
        socket.bind(InetSocketAddress(port))
        socket.needClientAuth = false
        val supported = socket.supportedProtocols.toSet()
        val wanted = listOf("TLSv1.3", "TLSv1.2").filter { it in supported }
        if (wanted.isNotEmpty()) {
            socket.enabledProtocols = wanted.toTypedArray()
        }
        return socket
    }

    companion object {
        private const val COMMON_NAME = "Open Interactive Share Monitor"
        private const val DNS_NAME = "openinteractive-share.local"
        private val keyStorePassword = charArrayOf('o', 'i', 's', '-', 'e', 'p', 'h', 'e', 'm', 'e', 'r', 'a', 'l')

        fun create(): TlsIdentity {
            val generator = KeyPairGenerator.getInstance("EC")
            generator.initialize(ECGenParameterSpec("secp256r1"), SecureRandom())
            val keyPair = generator.generateKeyPair()

            val signatureAlgorithm = Der.sequence(Der.oid("1.2.840.10045.4.3.2"))
            val name = Der.sequence(
                Der.set(
                    Der.sequence(
                        Der.oid("2.5.4.3"),
                        Der.utf8(COMMON_NAME)
                    )
                )
            )

            val calendar = Calendar.getInstance(TimeZone.getTimeZone("UTC"))
            calendar.add(Calendar.DAY_OF_YEAR, -365)
            val notBefore = calendar.time
            calendar.add(Calendar.DAY_OF_YEAR, 4015)
            val notAfter = calendar.time

            val extensions = Der.sequence(
                extension("2.5.29.19", critical = true, value = Der.sequence()),
                extension(
                    "2.5.29.15",
                    critical = true,
                    value = Der.bitString(byteArrayOf(0x80.toByte()), unusedBits = 7)
                ),
                extension(
                    "2.5.29.37",
                    critical = false,
                    value = Der.sequence(Der.oid("1.3.6.1.5.5.7.3.1"))
                ),
                extension(
                    "2.5.29.17",
                    critical = false,
                    value = Der.sequence(Der.contextPrimitive(2, DNS_NAME.toByteArray(Charsets.US_ASCII)))
                )
            )

            val serial = BigInteger(1, SecureRandom().generateSeed(16))
            val tbs = Der.sequence(
                Der.explicit(0, Der.integer(2)),
                Der.integer(serial),
                signatureAlgorithm,
                name,
                Der.sequence(Der.utcTime(notBefore), Der.utcTime(notAfter)),
                name,
                keyPair.public.encoded,
                Der.explicit(3, extensions)
            )

            val signer = Signature.getInstance("SHA256withECDSA")
            signer.initSign(keyPair.private)
            signer.update(tbs)
            val signature = signer.sign()

            val certificateBytes = Der.sequence(tbs, signatureAlgorithm, Der.bitString(signature))
            val certificate = CertificateFactory.getInstance("X.509")
                .generateCertificate(ByteArrayInputStream(certificateBytes)) as X509Certificate
            certificate.verify(keyPair.public)

            val digest = MessageDigest.getInstance("SHA-256").digest(certificate.encoded)
            val fingerprint = digest.joinToString("") { "%02X".format(it.toInt() and 0xFF) }
            return TlsIdentity(keyPair, certificate, fingerprint)
        }

        private fun extension(oid: String, critical: Boolean, value: ByteArray): ByteArray =
            Der.sequence(
                Der.oid(oid),
                if (critical) Der.boolean(true) else ByteArray(0),
                Der.octetString(value)
            )

        private fun createContext(keyPair: KeyPair, certificate: X509Certificate): SSLContext {
            val keyStore = KeyStore.getInstance("PKCS12")
            keyStore.load(null, null)
            keyStore.setKeyEntry(
                "monitor",
                keyPair.private,
                keyStorePassword,
                arrayOf(certificate)
            )
            val keyManagerFactory = KeyManagerFactory.getInstance(KeyManagerFactory.getDefaultAlgorithm())
            keyManagerFactory.init(keyStore, keyStorePassword)
            val context = SSLContext.getInstance("TLS")
            context.init(keyManagerFactory.keyManagers, null, SecureRandom())
            return context
        }
    }
}

/** Configures a server-side SSLSocket with strong protocols and no client certificate requirement. */
fun SSLSocket.configureServer() {
    needClientAuth = false
    val supported = supportedProtocols.toSet()
    val wanted = listOf("TLSv1.3", "TLSv1.2").filter { it in supported }
    if (wanted.isNotEmpty()) {
        enabledProtocols = wanted.toTypedArray()
    }
}
