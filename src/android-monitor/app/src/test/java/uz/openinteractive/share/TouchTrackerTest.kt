package uz.openinteractive.share

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import uz.openinteractive.share.ui.TouchAction
import uz.openinteractive.share.ui.TouchTracker

class TouchTrackerTest {
    private fun tracker() = TouchTracker(touchSlopPx = 10f, scrollStepPx = 36f)

    @Test
    fun tapEmitsSingleClickOnRelease() {
        val t = tracker()
        assertTrue(t.onDown(100f, 100f).isEmpty())
        assertTrue(t.onMove(102f, 101f).isEmpty())
        val actions = t.onUp(102f, 101f)
        assertEquals(1, actions.size)
        assertTrue(actions[0] is TouchAction.Click)
    }

    @Test
    fun dragStartsAfterSlopAndReleases() {
        val t = tracker()
        t.onDown(100f, 100f)
        val start = t.onMove(130f, 100f)
        assertEquals(2, start.size)
        assertTrue(start[0] is TouchAction.Down)
        assertTrue(start[1] is TouchAction.Move)

        val move = t.onMove(160f, 120f)
        assertEquals(1, move.size)
        assertTrue(move[0] is TouchAction.Move)

        val up = t.onUp(170f, 120f)
        assertEquals(1, up.size)
        assertTrue(up[0] is TouchAction.Up)
    }

    @Test
    fun longPressEmitsRightClickWithoutLeftDown() {
        val t = tracker()
        t.onDown(50f, 60f)
        val press = t.onLongPress()
        assertEquals(1, press.size)
        assertTrue(press[0] is TouchAction.RightClick)
        assertTrue(t.onUp(50f, 60f).isEmpty())
    }

    @Test
    fun movingBeyondSlopCancelsLongPressPath() {
        val t = tracker()
        t.onDown(50f, 60f)
        t.onMove(80f, 60f)
        assertTrue(t.onLongPress().isEmpty())
    }

    @Test
    fun twoFingerScrollEmitsWheelNotches() {
        val t = tracker()
        t.onDown(100f, 100f)
        t.onMultiTouchStart(100f, 100f)
        val actions = t.onScroll(0f, 72f, 100f, 100f)
        assertEquals(2, actions.size)
        assertTrue(actions.all { it is TouchAction.Scroll && it.deltaY == 120 })

        t.onScroll(0f, -36f, 100f, 100f)
        t.onMultiTouchEnd()
        assertTrue(t.onUp(100f, 100f).isEmpty())
    }

    @Test
    fun secondFingerDuringDragCancelsHeldButton() {
        val t = tracker()
        t.onDown(100f, 100f)
        t.onMove(140f, 100f)
        val cancel = t.onMultiTouchStart(140f, 100f)
        assertEquals(1, cancel.size)
        assertTrue(cancel[0] is TouchAction.Cancel)
    }

    @Test
    fun twoFingerGestureDoesNotProduceClick() {
        val t = tracker()
        t.onDown(100f, 100f)
        t.onMultiTouchStart(100f, 100f)
        t.onScroll(0f, 10f, 100f, 100f)
        t.onMultiTouchEnd()
        assertTrue(t.onUp(100f, 100f).isEmpty())
    }
}
