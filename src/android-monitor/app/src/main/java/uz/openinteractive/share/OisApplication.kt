package uz.openinteractive.share

import android.app.Application
import android.util.Log

/**
 * Application entry point.
 *
 * Its only job is to make crashes diagnosable on a real panel: an uncaught
 * exception is written to logcat under a dedicated tag before the process dies,
 * so a field report can always tell a crash apart from a transport failure.
 * The exception is not swallowed — the default handling continues unchanged.
 */
class OisApplication : Application() {

    override fun onCreate() {
        super.onCreate()
        installCrashLogger()
    }

    private fun installCrashLogger() {
        val previous = Thread.getDefaultUncaughtExceptionHandler()
        Thread.setDefaultUncaughtExceptionHandler { thread, throwable ->
            try {
                Log.e(TAG, "uncaught exception on ${thread.name}", throwable)
            } catch (_: Throwable) {
                // Logging must never mask the original failure.
            }
            previous?.uncaughtException(thread, throwable)
        }
    }

    private companion object {
        const val TAG = "OIS-Crash"
    }
}
