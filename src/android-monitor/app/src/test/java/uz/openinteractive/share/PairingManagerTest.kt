package uz.openinteractive.share

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.util.Random
import uz.openinteractive.share.protocol.PairValidation
import uz.openinteractive.share.protocol.PairingManager
import uz.openinteractive.share.protocol.Protocol
import uz.openinteractive.share.protocol.SessionGate

class PairingManagerTest {
    private class Clock(var now: Long = 1_000_000L) {
        fun advance(ms: Long) {
            now += ms
        }
    }

    @Test
    fun codeIsSixDigits() {
        val manager = PairingManager(random = Random(42))
        val code = manager.currentCode()
        assertEquals(6, code.length)
        assertTrue(code.all { it in '0'..'9' })
    }

    @Test
    fun codeExpiresAfterDefaultTtl() {
        val clock = Clock()
        val manager = PairingManager(random = Random(7), clock = { clock.now })
        val first = manager.currentCode()
        assertEquals(Protocol.PAIRING_CODE_TTL_MS, manager.remainingMs())

        clock.advance(Protocol.PAIRING_CODE_TTL_MS - 1)
        assertEquals(first, manager.currentCode())
        assertEquals(1L, manager.remainingMs())

        clock.advance(1)
        val second = manager.currentCode()
        assertNotEquals(first, second)
        assertEquals(Protocol.PAIRING_CODE_TTL_MS, manager.remainingMs())
    }

    @Test
    fun wrongAndExpiredCodesAreRejected() {
        val clock = Clock()
        val manager = PairingManager(random = Random(9), clock = { clock.now })
        val code = manager.currentCode()

        assertEquals(PairValidation.INVALID, manager.validate("000000", clock.now))

        clock.advance(Protocol.PAIRING_CODE_TTL_MS + 1)
        assertNotEquals(PairValidation.OK, manager.validate(code, clock.now))
    }

    @Test
    fun fiveFailuresTriggerTemporaryLockout() {
        val clock = Clock()
        val manager = PairingManager(random = Random(11), clock = { clock.now })
        val initial = manager.currentCode()

        repeat(4) {
            assertEquals(PairValidation.INVALID, manager.validate("999999", clock.now))
        }
        assertEquals(PairValidation.LOCKED, manager.validate("999999", clock.now))
        assertTrue(manager.lockedSeconds() > 0)

        val newCode = manager.currentCode()
        assertNotEquals(initial, newCode)
        assertEquals(PairValidation.LOCKED, manager.validate(newCode, clock.now))

        clock.advance(Protocol.PAIRING_LOCKOUT_MS + 1)
        assertEquals(PairValidation.OK, manager.validate(newCode, clock.now))
    }

    @Test
    fun correctCodeResetsFailureCount() {
        val clock = Clock()
        val manager = PairingManager(random = Random(13), clock = { clock.now })
        val code = manager.currentCode()

        repeat(3) {
            assertEquals(PairValidation.INVALID, manager.validate("000000", clock.now))
        }
        assertEquals(PairValidation.OK, manager.validate(code, clock.now))
        repeat(3) {
            assertEquals(PairValidation.INVALID, manager.validate("000000", clock.now))
        }
        assertEquals(PairValidation.OK, manager.validate(code, clock.now))
    }

    @Test
    fun invalidateMakesCodeSingleUse() {
        val clock = Clock()
        val manager = PairingManager(random = Random(17), clock = { clock.now })
        val old = manager.currentCode()
        manager.invalidate()
        val current = manager.currentCode()
        assertNotEquals(old, current)
        assertEquals(PairValidation.INVALID, manager.validate(old, clock.now))
        assertNotNull(current)
    }

    @Test
    fun onlyOneSessionCanBeOpen() {
        val gate = SessionGate()
        assertTrue(gate.tryOpen())
        assertTrue(gate.isActive())
        assertTrue(!gate.tryOpen())
        gate.close()
        assertTrue(gate.tryOpen())
    }
}
