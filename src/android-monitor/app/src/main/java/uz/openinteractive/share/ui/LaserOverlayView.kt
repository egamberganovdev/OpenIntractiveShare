package uz.openinteractive.share.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.os.SystemClock
import android.util.AttributeSet
import android.view.MotionEvent
import android.view.View

/**
 * Presentation laser pointer overlay. Stays View.GONE unless the user explicitly
 * toggles Laser mode in the floating controls bar, leaving normal touch screen
 * control 100% unobstructed. Supports 3-finger tap pass-through to reveal controls.
 */
class LaserOverlayView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null
) : View(context, attrs) {

    private data class TrailPoint(val x: Float, val y: Float, val createdAt: Long)

    var onThreeFingerTap: (() -> Unit)? = null

    private val trail = ArrayList<TrailPoint>()
    private val fadeDurationMs = 900L
    private var maxPointers = 0
    private var threeFingerDownAt = 0L

    private val glowPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.argb(90, 255, 59, 92)
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeWidth = 18f * resources.displayMetrics.density
    }

    private val corePaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.rgb(255, 75, 105)
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeWidth = 5f * resources.displayMetrics.density
    }

    private val dotPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.WHITE
        style = Paint.Style.FILL
    }

    fun clearTrail() {
        trail.clear()
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val now = SystemClock.uptimeMillis()
        trail.removeAll { now - it.createdAt > fadeDurationMs }
        if (trail.isEmpty()) {
            return
        }

        for (i in 1 until trail.size) {
            val prev = trail[i - 1]
            val curr = trail[i]
            if (curr.createdAt - prev.createdAt > 180L) {
                continue
            }
            val life = (1f - (now - curr.createdAt).toFloat() / fadeDurationMs).coerceIn(0f, 1f)
            glowPaint.alpha = (life * 110f).toInt()
            corePaint.alpha = (life * 255f).toInt()
            canvas.drawLine(prev.x, prev.y, curr.x, curr.y, glowPaint)
            canvas.drawLine(prev.x, prev.y, curr.x, curr.y, corePaint)
        }

        val head = trail.last()
        val headLife = (1f - (now - head.createdAt).toFloat() / fadeDurationMs).coerceIn(0f, 1f)
        if (headLife > 0.05f) {
            dotPaint.alpha = (headLife * 255f).toInt()
            canvas.drawCircle(head.x, head.y, 4.5f * resources.displayMetrics.density, dotPaint)
        }

        if (trail.isNotEmpty()) {
            postInvalidateOnAnimation()
        }
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        val now = SystemClock.uptimeMillis()
        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                maxPointers = 1
                threeFingerDownAt = 0L
                trail.add(TrailPoint(event.x, event.y, now))
                postInvalidateOnAnimation()
                return true
            }

            MotionEvent.ACTION_POINTER_DOWN -> {
                if (event.pointerCount > maxPointers) {
                    maxPointers = event.pointerCount
                }
                if (event.pointerCount == 3) {
                    threeFingerDownAt = now
                }
                return true
            }

            MotionEvent.ACTION_MOVE -> {
                if (event.pointerCount == 1) {
                    trail.add(TrailPoint(event.x, event.y, now))
                    postInvalidateOnAnimation()
                }
                return true
            }

            MotionEvent.ACTION_UP -> {
                if (maxPointers == 3 && now - threeFingerDownAt <= 450L) {
                    onThreeFingerTap?.invoke()
                }
                maxPointers = 0
                return true
            }

            MotionEvent.ACTION_CANCEL -> {
                maxPointers = 0
                return true
            }
        }
        return super.onTouchEvent(event)
    }

    override fun performClick(): Boolean {
        super.performClick()
        return true
    }
}
