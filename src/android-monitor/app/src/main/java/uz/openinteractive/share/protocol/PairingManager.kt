package uz.openinteractive.share.protocol

import java.security.SecureRandom
import java.util.Locale
import java.util.Random

enum class PairValidation {
    OK,
    INVALID,
    EXPIRED,
    LOCKED
}

/**
 * Pairing-code state machine. Codes are generated with a CSPRNG, expire after
 * 120 seconds by default and failed attempts trigger a temporary lockout.
 */
class PairingManager(
    private val random: Random = SecureRandom(),
    private val clock: () -> Long = System::currentTimeMillis,
    private val ttlMs: Long = Protocol.PAIRING_CODE_TTL_MS,
    private val maxAttempts: Int = Protocol.PAIRING_MAX_ATTEMPTS,
    private val lockoutMs: Long = Protocol.PAIRING_LOCKOUT_MS
) {
    private var code: Int = 0
    private var expiresAtMs: Long = 0
    private var failedAttempts: Int = 0
    private var lockedUntilMs: Long = 0

    init {
        generate(clock())
    }

    @Synchronized
    fun currentCode(now: Long = clock()): String {
        refreshIfExpired(now)
        return format(code)
    }

    @Synchronized
    fun remainingMs(now: Long = clock()): Long {
        refreshIfExpired(now)
        return (expiresAtMs - now).coerceAtLeast(0)
    }

    @Synchronized
    fun lockedSeconds(now: Long = clock()): Int {
        val remaining = lockedUntilMs - now
        return if (remaining > 0) ((remaining + 999) / 1000).toInt() else 0
    }

    @Synchronized
    fun validate(input: String, now: Long = clock()): PairValidation {
        refreshIfExpired(now)

        if (now < lockedUntilMs) {
            return PairValidation.LOCKED
        }

        if (input == format(code)) {
            failedAttempts = 0
            return PairValidation.OK
        }

        failedAttempts++
        if (failedAttempts >= maxAttempts) {
            failedAttempts = 0
            lockedUntilMs = now + lockoutMs
            generate(now)
            return PairValidation.LOCKED
        }

        return PairValidation.INVALID
    }

    /** Makes the current code unusable and creates a fresh one on next access. */
    @Synchronized
    fun invalidate(now: Long = clock()) {
        expiresAtMs = now
        failedAttempts = 0
    }

    @Synchronized
    fun forceNew(now: Long = clock()): String {
        generate(now)
        return format(code)
    }

    private fun refreshIfExpired(now: Long) {
        if (now >= expiresAtMs) {
            generate(now)
        }
    }

    private fun generate(now: Long) {
        var next: Int
        do {
            next = 100_000 + random.nextInt(900_000)
        } while (next == code && random.nextInt(10) != 0)

        code = next
        expiresAtMs = now + ttlMs
        failedAttempts = 0
    }

    private fun format(value: Int): String = String.format(Locale.US, "%06d", value)
}

class SessionGate {
    private var active = false

    @Synchronized
    fun tryOpen(): Boolean {
        if (active) {
            return false
        }
        active = true
        return true
    }

    @Synchronized
    fun close() {
        active = false
    }

    @Synchronized
    fun isActive(): Boolean = active
}
