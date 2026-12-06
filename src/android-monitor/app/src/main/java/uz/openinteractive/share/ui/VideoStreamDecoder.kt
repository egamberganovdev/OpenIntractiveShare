package uz.openinteractive.share.ui

import android.graphics.Bitmap
import android.graphics.BitmapFactory
import android.os.Handler
import android.os.SystemClock
import java.util.concurrent.ConcurrentLinkedQueue
import java.util.concurrent.Executors
import java.util.concurrent.RejectedExecutionException
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicLong
import uz.openinteractive.share.protocol.VideoFrame

/**
 * Decodes incoming JPEG/PNG video frames off the network thread and publishes them
 * on the main thread.
 *
 * Uses full-accuracy IDCT (`inPreferQualityOverSpeed`) and a time-guarded `inBitmap`
 * pool (minimum 40ms GPU RenderThread cooldown before reuse) so 60 FPS streams avoid
 * GC stutter without visual tearing.
 */
class VideoStreamDecoder(
    private val handler: Handler,
    private val listener: Listener
) {
    interface Listener {
        fun onFrameDecoded(
            bitmap: Bitmap,
            frame: VideoFrame,
            arrivedAtMs: Long,
            transportAgeMs: Long
        )

        fun onFrameDropped(reason: String)
    }

    private class PooledBitmap(
        val bitmap: Bitmap,
        val retiredAtMs: Long
    )

    private val pending = LatestFrameSlot<PendingFrame>()
    private val draining = AtomicBoolean(false)
    private val running = AtomicBoolean(true)
    private val bitmapPool = ConcurrentLinkedQueue<PooledBitmap>()

    private val executor = Executors.newSingleThreadExecutor { runnable ->
        Thread(runnable, "ois-decode").apply {
            isDaemon = true
            priority = Thread.MAX_PRIORITY
        }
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

        val rawAge = System.currentTimeMillis() - frame.timestampMs
        bestTransportAge.updateAndGet { current -> if (rawAge < current) rawAge else current }

        val pendingFrame = PendingFrame(frame, SystemClock.elapsedRealtime(), rawAge)
        if (pending.offer(pendingFrame)) {
            replaced.incrementAndGet()
        }

        scheduleDrain()
    }

    /** Returns a retired display Bitmap back to the decoder pool after GPU rendering. */
    fun recycleBitmap(bitmap: Bitmap) {
        if (!running.get() || bitmap.isRecycled || !bitmap.isMutable) {
            if (!bitmap.isRecycled) {
                bitmap.recycle()
            }
            return
        }
        if (bitmapPool.size < 4) {
            bitmapPool.offer(PooledBitmap(bitmap, SystemClock.elapsedRealtime()))
        } else {
            bitmap.recycle()
        }
    }

    /** Drops any waiting frame and clears pooled bitmaps; called when a session ends. */
    fun reset() {
        pending.clear()
        clearPool()
    }

    fun close() {
        running.set(false)
        pending.clear()
        clearPool()
        executor.shutdownNow()
    }

    private fun clearPool() {
        while (true) {
            val entry = bitmapPool.poll() ?: break
            if (!entry.bitmap.isRecycled) {
                entry.bitmap.recycle()
            }
        }
    }

    private fun takeReusableBitmap(width: Int, height: Int): Bitmap? {
        val now = SystemClock.elapsedRealtime()
        val requiredBytes = width.toLong() * height.toLong() * 4L
        var checked = 0
        val maxCheck = bitmapPool.size
        while (checked < maxCheck) {
            checked++
            val entry = bitmapPool.poll() ?: return null
            val candidate = entry.bitmap
            if (candidate.isRecycled) {
                continue
            }
            if (now - entry.retiredAtMs < 40L) {
                bitmapPool.offer(entry)
                continue
            }
            if (candidate.isMutable &&
                candidate.width == width &&
                candidate.height == height &&
                candidate.config == Bitmap.Config.ARGB_8888 &&
                candidate.allocationByteCount.toLong() >= requiredBytes
            ) {
                return candidate
            }
            candidate.recycle()
        }
        return null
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
            if (pending.peek() != null) {
                scheduleDrain()
            }
        }
    }

    @Suppress("DEPRECATION")
    private fun decode(pendingFrame: PendingFrame) {
        val frame = pendingFrame.frame
        val reusable = takeReusableBitmap(frame.width, frame.height)
        val options = BitmapFactory.Options().apply {
            inMutable = true
            inScaled = false
            inDither = false
            inPreferQualityOverSpeed = true
            inPreferredConfig = Bitmap.Config.ARGB_8888
            if (reusable != null) {
                inBitmap = reusable
            }
        }

        val bitmap = try {
            BitmapFactory.decodeByteArray(frame.payload, frame.jpegOffset, frame.jpegLength, options)
        } catch (_: IllegalArgumentException) {
            reusable?.let {
                if (!it.isRecycled) it.recycle()
            }
            options.inBitmap = null
            try {
                BitmapFactory.decodeByteArray(frame.payload, frame.jpegOffset, frame.jpegLength, options)
            } catch (_: Throwable) {
                null
            }
        } catch (_: Throwable) {
            reusable?.let {
                if (!it.isRecycled) it.recycle()
            }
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
