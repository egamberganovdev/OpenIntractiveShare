package uz.openinteractive.share

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import uz.openinteractive.share.ui.VideoLayout

class VideoGeometryTest {
    @Test
    fun wideVideoGetsLetterboxTopBottom() {
        val geometry = VideoLayout.fit(viewWidth = 1000, viewHeight = 1000, videoWidth = 1600, videoHeight = 900)
        assertEquals(0f, geometry.left, 0.01f)
        assertEquals(1000f, geometry.right, 0.01f)
        assertEquals(218.75f, geometry.top, 0.01f)
        assertEquals(781.25f, geometry.bottom, 0.01f)

        val center = geometry.toNormalized(500f, 500f)
        assertTrue(center != null)
        assertEquals(0.5f, center!!.first, 0.001f)
        assertEquals(0.5f, center.second, 0.001f)
        assertNull(geometry.toNormalized(500f, 100f))
    }

    @Test
    fun tallVideoGetsPillarboxLeftRight() {
        val geometry = VideoLayout.fit(viewWidth = 1600, viewHeight = 900, videoWidth = 1024, videoHeight = 768)
        assertEquals(200f, geometry.left, 0.01f)
        assertEquals(1400f, geometry.right, 0.01f)
        assertEquals(0f, geometry.top, 0.01f)
        assertEquals(900f, geometry.bottom, 0.01f)
        assertNull(geometry.toNormalized(100f, 400f))

        val leftEdge = geometry.toNormalized(200f, 450f)
        assertTrue(leftEdge != null)
        assertEquals(0f, leftEdge!!.first, 0.001f)
    }

    @Test
    fun exactAspectRatioFillsView() {
        val geometry = VideoLayout.fit(1920, 1080, 1920, 1080)
        assertEquals(0f, geometry.left, 0.01f)
        assertEquals(0f, geometry.top, 0.01f)
        assertEquals(1920f, geometry.right, 0.01f)
        assertEquals(1080f, geometry.bottom, 0.01f)
        assertEquals(0.25f, geometry.toNormalized(480f, 270f)!!.first, 0.001f)
        assertFalse(geometry.contains(-1f, 0f))
    }

    @Test
    fun invalidSizesFallBackSafely() {
        val geometry = VideoLayout.fit(0, 0, 1920, 1080)
        assertTrue(geometry.width >= 1f)
        assertTrue(geometry.height >= 1f)
    }
}
