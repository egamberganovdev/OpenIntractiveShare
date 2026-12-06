package uz.openinteractive.share.ui

import android.content.Context
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.PointF
import android.graphics.RectF
import android.os.Handler
import android.os.Looper
import android.util.AttributeSet
import android.view.HapticFeedbackConstants
import android.view.MotionEvent
import android.view.View
import android.view.ViewConfiguration
import uz.openinteractive.share.protocol.InputActions

/**
 * Draws the received JPEG preserving aspect ratio and converts touch events into
 * normalized video coordinates. Letterbox/pillarbox areas are ignored.
 *
 * Also recognizes a clean 3-finger tap gesture to summon the hidden control bar
 * without obstructing the shared screen.
 */
class VideoTouchView @JvmOverloads constructor(
    context: Context,
    attrs: AttributeSet? = null
) : View(context, attrs) {

    interface Listener {
        fun onTouchAction(action: String, x: Double, y: Double, deltaX: Int, deltaY: Int): Boolean
    }

    var listener: Listener? = null
    var onBitmapRetired: ((Bitmap) -> Unit)? = null
    var onThreeFingerTap: (() -> Unit)? = null

    private val paint = Paint(Paint.ANTI_ALIAS_FLAG or Paint.FILTER_BITMAP_FLAG).apply {
        isDither = false
        isFilterBitmap = true
    }
    private val handler = Handler(Looper.getMainLooper())
    private val touchSlop = ViewConfiguration.get(context).scaledTouchSlop.toFloat()
    private val scrollStep = dp(36f)
    private val tracker = TouchTracker(touchSlop, scrollStep)
    private val longPressTimeout = ViewConfiguration.getLongPressTimeout().toLong()

    private var bitmap: Bitmap? = null
    private var geometry = VideoGeometry(0f, 0f, 1f, 1f)
    private var lastNormalized: PointF? = null
    private var lastMoveAt = 0L
    private var multiTouch = false
    private var activePointerId = -1
    private var lastCentroidX = 0f
    private var lastCentroidY = 0f
    private var longPressPending = false
    private var maxPointersInGesture = 0
    private var threeFingerDownAt = 0L
    private var threeFingerMoved = false

    private val longPressRunnable = Runnable {
        if (!longPressPending) {
            return@Runnable
        }
        longPressPending = false
        val actions = tracker.onLongPress()
        if (actions.isNotEmpty()) {
            emit(actions)
            performHapticFeedback(HapticFeedbackConstants.LONG_PRESS)
        }
    }

    fun setFrame(frame: Bitmap) {
        val previous = bitmap
        bitmap = frame
        geometry = VideoLayout.fit(width, height, frame.width, frame.height)
        previous?.let {
            if (it !== frame) {
                retireBitmap(it)
            }
        }
        invalidate()
    }

    fun clearFrame() {
        val previous = bitmap
        bitmap = null
        previous?.let { retireBitmap(it) }
        lastNormalized = null
        tracker.reset()
        invalidate()
    }

    private fun retireBitmap(old: Bitmap) {
        val cb = onBitmapRetired
        if (cb != null) {
            cb(old)
        } else if (!old.isRecycled) {
            old.recycle()
        }
    }

    fun sendRightClickAtLastPoint(): Boolean {
        val point = lastNormalized ?: PointF(0.5f, 0.5f)
        return listener?.onTouchAction(
            InputActions.RIGHT_CLICK,
            point.x.toDouble(),
            point.y.toDouble(),
            0,
            0
        ) ?: false
    }

    override fun onDraw(canvas: Canvas) {
        super.onDraw(canvas)
        canvas.drawColor(Color.BLACK)
        val frame = bitmap ?: return
        geometry = VideoLayout.fit(width, height, frame.width, frame.height)
        val destination = RectF(geometry.left, geometry.top, geometry.right, geometry.bottom)
        canvas.drawBitmap(frame, null, destination, paint)
    }

    override fun onSizeChanged(w: Int, h: Int, oldw: Int, oldh: Int) {
        super.onSizeChanged(w, h, oldw, oldh)
        bitmap?.let {
            geometry = VideoLayout.fit(w, h, it.width, it.height)
        }
    }

    override fun onTouchEvent(event: MotionEvent): Boolean {
        if (bitmap == null) {
            return false
        }

        when (event.actionMasked) {
            MotionEvent.ACTION_DOWN -> {
                activePointerId = event.getPointerId(0)
                multiTouch = false
                maxPointersInGesture = 1
                threeFingerMoved = false
                threeFingerDownAt = 0L
                val x = event.x
                val y = event.y
                if (!insideVideo(x, y)) {
                    tracker.reset()
                    return true
                }
                tracker.onDown(x, y)
                lastNormalized = normalize(x, y) ?: lastNormalized
                lastCentroidX = x
                lastCentroidY = y
                longPressPending = true
                handler.postDelayed(longPressRunnable, longPressTimeout)
                lastMoveAt = 0L
                return true
            }

            MotionEvent.ACTION_MOVE -> {
                if (multiTouch || event.pointerCount >= 2) {
                    handleMultiTouchMove(event)
                } else {
                    val index = event.findPointerIndex(activePointerId)
                    if (index < 0) {
                        return true
                    }
                    val x = event.getX(index)
                    val y = event.getY(index)
                    val dx = x - lastCentroidX
                    val dy = y - lastCentroidY
                    if (longPressPending && (dx * dx + dy * dy) > touchSlop * touchSlop) {
                        longPressPending = false
                        handler.removeCallbacks(longPressRunnable)
                    }
                    lastCentroidX = x
                    lastCentroidY = y
                    val actions = tracker.onMove(x, y)
                    if (actions.isNotEmpty()) {
                        val now = android.os.SystemClock.uptimeMillis()
                        val containsMove = actions.any { it is TouchAction.Move }
                        if (!containsMove || now - lastMoveAt >= 8L) {
                            emit(actions)
                            lastMoveAt = now
                        }
                    }
                }
                return true
            }

            MotionEvent.ACTION_POINTER_DOWN -> {
                longPressPending = false
                handler.removeCallbacks(longPressRunnable)
                multiTouch = true
                if (event.pointerCount > maxPointersInGesture) {
                    maxPointersInGesture = event.pointerCount
                }
                if (event.pointerCount == 3) {
                    threeFingerDownAt = android.os.SystemClock.uptimeMillis()
                    threeFingerMoved = false
                }
                val centroid = centroid(event)
                lastCentroidX = centroid.x
                lastCentroidY = centroid.y
                val actions = tracker.onMultiTouchStart(centroid.x, centroid.y)
                if (actions.isNotEmpty()) {
                    emit(actions)
                }
                return true
            }

            MotionEvent.ACTION_POINTER_UP -> {
                val liftedIndex = event.actionIndex
                if (event.pointerCount - 1 <= 1) {
                    tracker.onMultiTouchEnd()
                    val remainingIndex = if (liftedIndex == 0) 1 else 0
                    if (remainingIndex < event.pointerCount) {
                        lastCentroidX = event.getX(remainingIndex)
                        lastCentroidY = event.getY(remainingIndex)
                    }
                }
                return true
            }

            MotionEvent.ACTION_UP -> {
                longPressPending = false
                handler.removeCallbacks(longPressRunnable)
                val x = event.x
                val y = event.y
                if (!multiTouch) {
                    val actions = tracker.onUp(x, y)
                    emit(actions)
                } else {
                    tracker.onUp(x, y)
                    if (maxPointersInGesture == 3 &&
                        !threeFingerMoved &&
                        android.os.SystemClock.uptimeMillis() - threeFingerDownAt <= 450L
                    ) {
                        performHapticFeedback(HapticFeedbackConstants.CONTEXT_CLICK)
                        onThreeFingerTap?.invoke()
                    }
                }
                multiTouch = false
                maxPointersInGesture = 0
                activePointerId = -1
                return true
            }

            MotionEvent.ACTION_CANCEL -> {
                longPressPending = false
                handler.removeCallbacks(longPressRunnable)
                multiTouch = false
                maxPointersInGesture = 0
                activePointerId = -1
                emit(tracker.onCancel(lastCentroidX, lastCentroidY))
                return true
            }
        }

        return super.onTouchEvent(event)
    }

    override fun performClick(): Boolean {
        super.performClick()
        return true
    }

    override fun onDetachedFromWindow() {
        longPressPending = false
        handler.removeCallbacks(longPressRunnable)
        clearFrame()
        super.onDetachedFromWindow()
    }

    private fun handleMultiTouchMove(event: MotionEvent) {
        if (!multiTouch) {
            return
        }
        val centroid = centroid(event)
        val dx = centroid.x - lastCentroidX
        val dy = centroid.y - lastCentroidY
        if ((dx * dx + dy * dy) > touchSlop * touchSlop) {
            threeFingerMoved = true
        }
        lastCentroidX = centroid.x
        lastCentroidY = centroid.y
        if (event.pointerCount >= 3) {
            return
        }
        val actions = tracker.onScroll(dx, dy, centroid.x, centroid.y)
        if (actions.isNotEmpty()) {
            emit(actions)
        }
    }

    private fun centroid(event: MotionEvent): PointF {
        var x = 0f
        var y = 0f
        for (index in 0 until event.pointerCount) {
            x += event.getX(index)
            y += event.getY(index)
        }
        val count = event.pointerCount.coerceAtLeast(1)
        return PointF(x / count, y / count)
    }

    private fun insideVideo(x: Float, y: Float): Boolean =
        geometry.contains(x, y)

    private fun normalize(x: Float, y: Float): PointF? {
        val pair = geometry.toNormalized(x, y) ?: return null
        return PointF(pair.first, pair.second)
    }

    private fun emit(actions: List<TouchAction>) {
        for (action in actions) {
            when (action) {
                is TouchAction.Click -> send(InputActions.CLICK, action.x, action.y)
                is TouchAction.RightClick -> send(InputActions.RIGHT_CLICK, action.x, action.y)
                is TouchAction.Down -> send(InputActions.DOWN, action.x, action.y)
                is TouchAction.Move -> send(InputActions.MOVE, action.x, action.y)
                is TouchAction.Up -> send(InputActions.UP, action.x, action.y)
                is TouchAction.Cancel -> send(InputActions.CANCEL, action.x, action.y)
                is TouchAction.Scroll -> {
                    val point = lastNormalized ?: PointF(0.5f, 0.5f)
                    listener?.onTouchAction(
                        InputActions.SCROLL,
                        point.x.toDouble(),
                        point.y.toDouble(),
                        action.deltaX,
                        action.deltaY
                    )
                }
            }
        }
    }

    private fun send(action: String, x: Float, y: Float) {
        val point = normalize(x, y)
        if (point == null) {
            if (action == InputActions.UP || action == InputActions.CANCEL) {
                val fallback = lastNormalized ?: return
                listener?.onTouchAction(action, fallback.x.toDouble(), fallback.y.toDouble(), 0, 0)
            }
            return
        }
        lastNormalized = point
        listener?.onTouchAction(action, point.x.toDouble(), point.y.toDouble(), 0, 0)
    }

    private fun dp(value: Float): Float = value * resources.displayMetrics.density
}
