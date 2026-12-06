package uz.openinteractive.share.ui

import android.content.Context
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.Path
import android.util.AttributeSet
import android.view.MotionEvent
import android.view.View

/**
 * Interactive standby whiteboard ("Tezkor doska") for smartboards and touch screens.
 * Only displayed when the user selects the Sketch tab during standby; never active during streaming.
 */
class SketchPadView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null
) : View(context, attrs) {

    private data class Stroke(val path: Path, val color: Int, val widthPx: Float)

    private val strokes = ArrayList<Stroke>()
    private var currentPath: Path? = null
    private var lastX = 0f
    private var lastY = 0f
    private var activeColor = Color.parseColor("#22D3EE")
    private val strokeWidthPx = 5f * resources.displayMetrics.density

    private val paint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        style = Paint.Style.STROKE
        strokeCap = Paint.Cap.ROUND
        strokeJoin = Paint.Join.ROUND
    }

    private val gridPaint = Paint(Paint.ANTI_ALIAS_FLAG).apply {
        color = Color.argb(26, 148, 163, 184)
        strokeWidth = 1f * resources.displayMetrics.density
    }

    fun setPenColor(color: Int) {
        activeColor = color
    }

    fun clear() {
        strokes.clear()
        currentPath = null
        invalidate()
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        val step = 36f * resources.displayMetrics.density
        var x = step
        while (x < width) {
            var y = step
            while (y < height) {
                canvas.drawPoint(x, y, gridPaint)
                y += step
            }
            x += step
        }

        for (stroke in strokes) {
            paint.color = stroke.color
            paint.strokeWidth = stroke.widthPx
            canvas.drawPath(stroke.path, paint)
        }
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        val x = event.x
        val y = event.y

        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                parent?.requestDisallowInterceptTouchEvent(true)
                val path = Path().apply { moveTo(x, y) }
                currentPath = path
                strokes.add(Stroke(path, activeColor, strokeWidthPx))
                lastX = x
                lastY = y
                invalidate()
                return true
            }

            MotionEvent.ACTION_MOVE -> {
                val path = currentPath ?: return true
                val midX = (lastX + x) * 0.5f
                val midY = (lastY + y) * 0.5f
                path.quadTo(lastX, lastY, midX, midY)
                lastX = x
                lastY = y
                invalidate()
                return true
            }

            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> {
                currentPath?.lineTo(x, y)
                currentPath = null
                invalidate()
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
