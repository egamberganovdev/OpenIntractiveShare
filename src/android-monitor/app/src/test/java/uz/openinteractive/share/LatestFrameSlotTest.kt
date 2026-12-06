package uz.openinteractive.share

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import uz.openinteractive.share.ui.LatestFrameSlot

/**
 * Frame hand-off policy between the network reader and the decoder: a slow
 * consumer must never accumulate a backlog, and the freshest frame always wins.
 */
class LatestFrameSlotTest {

    @Test
    fun firstOfferDoesNotReplaceAnything() {
        val slot = LatestFrameSlot<Int>()
        assertFalse(slot.offer(1))
        assertEquals(1, slot.poll())
    }

    @Test
    fun newerFrameReplacesWaitingOne() {
        val slot = LatestFrameSlot<Int>()
        slot.offer(1)
        assertTrue(slot.offer(2))
        assertTrue(slot.offer(3))
        assertEquals(3, slot.poll())
        assertNull(slot.poll())
    }

    @Test
    fun pollEmptiesTheSlot() {
        val slot = LatestFrameSlot<Int>()
        slot.offer(7)
        assertEquals(7, slot.poll())
        assertNull(slot.peek())
    }

    @Test
    fun clearDropsPendingFrame() {
        val slot = LatestFrameSlot<Int>()
        slot.offer(5)
        slot.clear()
        assertNull(slot.poll())
    }

    @Test
    fun peekDoesNotConsume() {
        val slot = LatestFrameSlot<Int>()
        slot.offer(9)
        assertEquals(9, slot.peek())
        assertEquals(9, slot.poll())
    }
}
