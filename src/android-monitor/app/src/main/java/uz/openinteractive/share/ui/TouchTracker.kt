package uz.openinteractive.share.ui

import kotlin.math.abs
import kotlin.math.hypot

sealed class TouchAction {
    data class Click(val x: Float, val y: Float) : TouchAction()
    data class RightClick(val x: Float, val y: Float) : TouchAction()
    data class Down(val x: Float, val y: Float) : TouchAction()
    data class Move(val x: Float, val y: Float) : TouchAction()
    data class Up(val x: Float, val y: Float) : TouchAction()
    data class Scroll(val x: Float, val y: Float, val deltaX: Int, val deltaY: Int) : TouchAction()
    data class Cancel(val x: Float, val y: Float) : TouchAction()
}

/**
 * Pure touch gesture state machine (coordinates in view pixels). Kept free of
 * Android framework types so tap/drag/long-press/scroll behaviour is unit tested.
 *
 * Tap is emitted on release, drag starts after the touch slop, long press emits
 * a right click without first pressing the left button, and two-finger scrolling
 * cancels any in-progress left drag.
 */
class TouchTracker(
    private val touchSlopPx: Float,
    private val scrollStepPx: Float,
    private val wheelNotch: Int = 120
) {
    private enum class State { IDLE, PENDING, DRAGGING, LONG_PRESSED, SCROLLING, IGNORED }

    private var state = State.IDLE
    private var startX = 0f
    private var startY = 0f
    private var lastX = 0f
    private var lastY = 0f
    private var scrollAccumX = 0f
    private var scrollAccumY = 0f

    fun onDown(x: Float, y: Float): List<TouchAction> {
        state = State.PENDING
        startX = x
        startY = y
        lastX = x
        lastY = y
        return emptyList()
    }

    fun onMove(x: Float, y: Float): List<TouchAction> {
        lastX = x
        lastY = y
        return when (state) {
            State.PENDING -> {
                if (hypot(x - startX, y - startY) > touchSlopPx) {
                    state = State.DRAGGING
                    listOf(TouchAction.Down(startX, startY), TouchAction.Move(x, y))
                } else {
                    emptyList()
                }
            }
            State.DRAGGING -> listOf(TouchAction.Move(x, y))
            else -> emptyList()
        }
    }

    fun onUp(x: Float, y: Float): List<TouchAction> {
        lastX = x
        lastY = y
        val result = when (state) {
            State.PENDING -> {
                if (hypot(x - startX, y - startY) > touchSlopPx) {
                    listOf(
                        TouchAction.Down(startX, startY),
                        TouchAction.Move(x, y),
                        TouchAction.Up(x, y)
                    )
                } else {
                    listOf(TouchAction.Click(x, y))
                }
            }
            State.DRAGGING -> listOf(TouchAction.Up(x, y))
            else -> emptyList()
        }
        reset()
        return result
    }

    fun onLongPress(): List<TouchAction> {
        if (state != State.PENDING) {
            return emptyList()
        }
        state = State.LONG_PRESSED
        return listOf(TouchAction.RightClick(startX, startY))
    }

    fun onMultiTouchStart(x: Float, y: Float): List<TouchAction> {
        lastX = x
        lastY = y
        scrollAccumX = 0f
        scrollAccumY = 0f
        val result = if (state == State.DRAGGING) {
            listOf(TouchAction.Cancel(x, y))
        } else {
            emptyList()
        }
        state = State.SCROLLING
        return result
    }

    fun onScroll(deltaX: Float, deltaY: Float, x: Float, y: Float): List<TouchAction> {
        if (state != State.SCROLLING) {
            return emptyList()
        }
        lastX = x
        lastY = y
        scrollAccumX += deltaX
        scrollAccumY += deltaY
        val result = mutableListOf<TouchAction>()
        while (abs(scrollAccumY) >= scrollStepPx) {
            val direction = if (scrollAccumY > 0) 1 else -1
            result += TouchAction.Scroll(x, y, 0, direction * wheelNotch)
            scrollAccumY -= direction * scrollStepPx
        }
        while (abs(scrollAccumX) >= scrollStepPx) {
            val direction = if (scrollAccumX > 0) 1 else -1
            result += TouchAction.Scroll(x, y, direction * wheelNotch, 0)
            scrollAccumX -= direction * scrollStepPx
        }
        return result
    }

    fun onMultiTouchEnd(): List<TouchAction> {
        if (state == State.SCROLLING) {
            state = State.IGNORED
        }
        return emptyList()
    }

    fun onCancel(x: Float, y: Float): List<TouchAction> {
        lastX = x
        lastY = y
        val result = if (state == State.DRAGGING) {
            listOf(TouchAction.Cancel(x, y))
        } else {
            emptyList()
        }
        reset()
        return result
    }

    fun reset() {
        state = State.IDLE
        scrollAccumX = 0f
        scrollAccumY = 0f
    }

    fun stateName(): String = state.name
}
