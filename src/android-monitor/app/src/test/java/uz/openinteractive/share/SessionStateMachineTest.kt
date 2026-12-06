package uz.openinteractive.share

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import uz.openinteractive.share.session.MonitorState
import uz.openinteractive.share.session.SessionStateMachine

/**
 * Connection-state rules. These cover the "duplicate connection attempt" and
 * "conflicting state" defects that used to be found only on a device.
 */
class SessionStateMachineTest {

    @Test
    fun happyPathMovesIdleToStreamingAndBack() {
        val machine = SessionStateMachine()
        assertEquals(MonitorState.IDLE, machine.state)

        assertTrue(machine.beginApproval())
        assertEquals(MonitorState.AWAITING_APPROVAL, machine.state)

        assertTrue(machine.approvalDecided(accepted = true))
        assertEquals(MonitorState.APPROVED, machine.state)

        assertTrue(machine.sessionStarted())
        assertEquals(MonitorState.STREAMING, machine.state)

        assertTrue(machine.sessionEnded())
        assertEquals(MonitorState.IDLE, machine.state)
    }

    @Test
    fun secondPairRequestWhileAwaitingIsRefused() {
        val machine = SessionStateMachine()
        assertTrue(machine.beginApproval())
        assertFalse(machine.beginApproval())
        assertEquals(MonitorState.AWAITING_APPROVAL, machine.state)
    }

    @Test
    fun pairRequestWhileStreamingIsRefused() {
        val machine = SessionStateMachine()
        machine.beginApproval()
        machine.approvalDecided(accepted = true)
        machine.sessionStarted()

        assertFalse(machine.beginApproval())
        assertEquals(MonitorState.STREAMING, machine.state)
    }

    @Test
    fun rejectedApprovalReturnsToIdle() {
        val machine = SessionStateMachine()
        machine.beginApproval()
        assertTrue(machine.approvalDecided(accepted = false))
        assertEquals(MonitorState.IDLE, machine.state)
        assertTrue(machine.beginApproval())
    }

    @Test
    fun duplicateSessionStartedIsIgnored() {
        val machine = SessionStateMachine()
        machine.beginApproval()
        machine.approvalDecided(accepted = true)
        assertTrue(machine.sessionStarted())
        assertFalse(machine.sessionStarted())
    }

    @Test
    fun abortAfterApprovalDoesNotReportAStreamingSession() {
        val machine = SessionStateMachine()
        machine.beginApproval()
        machine.approvalDecided(accepted = true)

        // The PC vanished between approval and session.ready.
        assertFalse(machine.sessionEnded())
        assertEquals(MonitorState.IDLE, machine.state)
    }

    @Test
    fun duplicateSessionEndedDoesNotReportTwice() {
        val machine = SessionStateMachine()
        machine.beginApproval()
        machine.approvalDecided(accepted = true)
        machine.sessionStarted()

        assertTrue(machine.sessionEnded())
        assertFalse(machine.sessionEnded())
        assertEquals(MonitorState.IDLE, machine.state)
    }

    @Test
    fun resetReturnsToIdleFromEveryState() {
        val machine = SessionStateMachine()
        machine.beginApproval()
        machine.approvalDecided(accepted = true)
        machine.sessionStarted()
        machine.reset()
        assertEquals(MonitorState.IDLE, machine.state)
    }
}
