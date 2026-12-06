package uz.openinteractive.share.ui

import kotlin.math.min

data class VideoGeometry(
    val left: Float,
    val top: Float,
    val right: Float,
    val bottom: Float
) {
    val width: Float get() = (right - left).coerceAtLeast(1f)
    val height: Float get() = (bottom - top).coerceAtLeast(1f)

    fun contains(x: Float, y: Float): Boolean =
        x >= left && x <= right && y >= top && y <= bottom

    /** Returns normalized coordinates inside the video image, or null in a letterbox bar. */
    fun toNormalized(x: Float, y: Float): Pair<Float, Float>? {
        if (!contains(x, y)) {
            return null
        }
        val nx = ((x - left) / width).coerceIn(0f, 1f)
        val ny = ((y - top) / height).coerceIn(0f, 1f)
        return nx to ny
    }
}

object VideoLayout {
    /** Fits video inside a view while preserving aspect ratio (letterbox/pillarbox). */
    fun fit(viewWidth: Int, viewHeight: Int, videoWidth: Int, videoHeight: Int): VideoGeometry {
        if (viewWidth <= 0 || viewHeight <= 0) {
            return VideoGeometry(0f, 0f, 1f, 1f)
        }
        if (videoWidth <= 0 || videoHeight <= 0) {
            return VideoGeometry(0f, 0f, viewWidth.toFloat(), viewHeight.toFloat())
        }

        val scale = min(viewWidth.toFloat() / videoWidth, viewHeight.toFloat() / videoHeight)
        val width = videoWidth * scale
        val height = videoHeight * scale
        val left = (viewWidth - width) / 2f
        val top = (viewHeight - height) / 2f
        return VideoGeometry(left, top, left + width, top + height)
    }
}
