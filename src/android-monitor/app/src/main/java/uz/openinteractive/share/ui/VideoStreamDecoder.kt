package uz.openinteractive.share.ui

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Handler
import android.os.SystemClock
import java.util.concurrent.Executors
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import uz.openinteractive.share.protocol.VideoFrame

/**
 * Decodes incoming JPEG frames off the network thread and publishes them on the
 * main thread.
 *
 * Back-pressure policy: at most one frame may wait for the decoder. A newer
 * frame replaces the waiting one, so the decoder always renders the freshest
 * available image, latency cannot accumulate and no queue can grow without
 * bound. Decoding is single-threaded, so bitmaps are never decoded in parallel.
 */
class VideoStreamDecoder(
    private val handler: Handler,
    private val listener: Listener
) {
    interface Listener {
        /**
         * Called on the main thread for every frame that should be displayed.
         *
         * [arrivedAtMs] is the monitor uptime when the frame was read from the
         * socket, so `now - arrivedAtMs` gives the monitor-side pipeline delay
         * (queue + decode + main thread) with a single clock.
         *
         * [transportAgeMs] is the PC-to-monitor age of the frame (capture,
         * encode, queueing, network) relative to the best value seen in this
         * session. It is derived from the PC capture timestamp filtered with a
         * minimum, so unsynchronized clocks only add a constant offset that the
         * filter removes.
         */
        fun onFrameDecoded(
            bitmap: Bitmap,
            frame: VideoFrame,
            arrivedAtMs: Long,
            transportAgeMs: Long
        )

        /** Called on the main thread when a frame could not be decoded. */
        fun onFrameDropped(reason: String)
    }

    private val pending = LatestFrameSlot<PendingFrame>()
    private val draining = AtomicBoolean(false)
    private val running = AtomicBoolean(true)

    private val executor = Executors.newSingleThreadExecutor { runnable ->
        Thread(runnable, "ois-decode").apply { isDaemon = true }
    }

    private val received = AtomicLong(0)
    private val receivedBytes = AtomicLong(0)
    private val decoded = AtomicLong(0)
    private val replaced = AtomicLong(0)
    private val failed = AtomicLong(0)
    private val bestTransportAge = AtomicLong(Long.MAX_VALUE)

    val receivedFrames: Long get() = received.get()
    val receivedBytesTotal: Long get() = receivedBytes.get()
    val decodedFrames: Long get() = decoded.get()
    val replacedFrames: Long get() = replaced.get()
    val failedDecodes: Long get() = failed.get()

    fun offer(frame: VideoFrame) {
        if (!running.get()) {
            return
        }

        received.incrementAndGet()
        receivedBytes.addAndGet(frame.jpegLength.toLong())

        // Wall-clock difference between the PC capture timestamp and the local
        // clock at arrival: it contains the true transport age plus an unknown
        // constant clock offset, so the minimum observed value is used as the
        // zero reference (one-way delay estimation).
        val rawAge = System.currentTimeMillis() - frame.timestampMs
        bestTransportAge.updateAndGet { current -> if (rawAge < current) rawAge else current }

        val pendingFrame = PendingFrame(frame, SystemClock.elapsedRealtime(), rawAge)
        if (pending.offer(pendingFrame)) {
            replaced.incrementAndGet()
        }

        scheduleDrain()
    }

    /** Drops any waiting frame; called when a session ends. */
    fun reset() {
        pending.clear()
    }

    fun close() {
        running.set(false)
        pending.clear()
        executor.shutdownNow()
    }

    private fun scheduleDrain() {
        if (!running.get()) {
            return
        }
        if (!draining.compareAndSet(false, true)) {
            return
        }

        try {
            executor.execute { drain() }
        } catch (_: RejectedExecutionException) {
            draining.set(false)
        }
    }

    private fun drain() {
        try {
            while (running.get()) {
                val frame = pending.poll() ?: break
                decode(frame)
            }
        } finally {
            draining.set(false)
            // Close the lost-wakeup window: anything offered after this point
            // schedules a new drain, anything offered before is still pending.
            if (pending.peek() != null) {
                scheduleDrain()
            }
        }
    }

    private fun decode(pendingFrame: PendingFrame) {
        val frame = pendingFrame.frame
        val bitmap = try {
            BitmapFactory.decodeByteArray(frame.payload, frame.jpegOffset, frame.jpegLength)
        } catch (_: Throwable) {
            null
        }

        if (bitmap == null) {
            failed.incrementAndGet()
            if (running.get()) {
                handler.post { if (running.get()) listener.onFrameDropped("decode_failed") }
            }
            return
        }

        decoded.incrementAndGet()

        val floor = bestTransportAge.get()
        val transportAgeMs = if (floor == Long.MAX_VALUE) {
            -1L
        } else {
            (pendingFrame.rawTransportAgeMs - floor).coerceAtLeast(0L)
        }

        handler.post {
            if (!running.get()) {
                if (!bitmap.isRecycled) {
                    bitmap.recycle()
                }
                return@post
            }
            listener.onFrameDecoded(bitmap, frame, pendingFrame.arrivedAtMs, transportAgeMs)
        }
    }

    private class PendingFrame(
        val frame: VideoFrame,
        val arrivedAtMs: Long,
        val rawTransportAgeMs: Long
    )
}
