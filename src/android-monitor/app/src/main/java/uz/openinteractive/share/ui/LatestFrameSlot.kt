package uz.openinteractive.share.ui

import java.util.concurrent.atomic.AtomicReference

/**
 * Single-slot hand-off used between the network reader and the decoder.
 *
 * A newer frame replaces whatever is still waiting, so the queue can never grow
 * and a slow decoder always works on the most recent image instead of a
 * backlog. The whole policy is pure Kotlin so it is unit tested without Android.
 */
class LatestFrameSlot<T : Any> {
    private val slot = AtomicReference<T?>(null)

    /** Stores [value]; returns true when an older pending item was replaced. */
    fun offer(value: T): Boolean = slot.getAndSet(value) != null

    /** Removes and returns the pending item, if any. */
    fun poll(): T? = slot.getAndSet(null)

    fun peek(): T? = slot.get()

    fun clear() {
        slot.set(null)
    }
}
