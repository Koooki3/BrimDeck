package dev.brimdeck.jetbrains

import java.io.Closeable
import java.io.RandomAccessFile
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.charset.StandardCharsets
import java.security.MessageDigest
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference

/**
 * Minimal local Named Pipe client speaking BrimDeck's 4-byte little-endian length-prefixed UTF-8 JSON frame protocol.
 * Zero external network sockets; connects strictly to the current user's local BrimDeck pipe with enforced deadlines.
 */
object BrimDeckPipeClient {
    private const val MAX_FRAME = 64 * 1024
    private const val DEFAULT_TIMEOUT_MS = 3000L

    private val watchdog = Executors.newSingleThreadScheduledExecutor { runnable ->
        Thread(runnable, "BrimDeck-PipeWatchdog").apply { isDaemon = true }
    }

    fun computePipeName(sessionId: Int, userSid: String): String {
        val digest = MessageDigest.getInstance("SHA-256")
            .digest(userSid.toByteArray(StandardCharsets.UTF_8))
            .joinToString("") { "%02x".format(it) }
            .substring(0, 16)
        return "BrimDeck.Notices.$sessionId.$digest"
    }

    fun sendFrame(
        pipePath: String,
        jsonPayload: String,
        timeoutMs: Long = DEFAULT_TIMEOUT_MS,
        activeConnections: MutableSet<Closeable>? = null
    ): String? {
        val bytes = jsonPayload.toByteArray(StandardCharsets.UTF_8)
        if (bytes.size > MAX_FRAME) return null

        val pipeRef = AtomicReference<RandomAccessFile?>()
        val cancelled = AtomicBoolean(false)
        val worker = Thread.currentThread()
        val handle = Closeable {
            cancelled.set(true)
            runCatching { pipeRef.getAndSet(null)?.close() }
            worker.interrupt()
        }
        activeConnections?.add(handle)
        val deadline = watchdog.schedule({ handle.close() }, timeoutMs.coerceAtLeast(100L), TimeUnit.MILLISECONDS)

        return try {
            if (cancelled.get()) return null
            val pipe = RandomAccessFile(pipePath, "rw")
            if (!pipeRef.compareAndSet(null, pipe) || cancelled.get()) {
                runCatching { pipe.close() }
                return null
            }
            val header = ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN).putInt(bytes.size).array()
            pipe.write(header)
            pipe.write(bytes)

            val replyHeader = ByteArray(4)
            pipe.readFully(replyHeader)
            val replyLen = ByteBuffer.wrap(replyHeader).order(ByteOrder.LITTLE_ENDIAN).int
            if (replyLen !in 1..MAX_FRAME) return null
            val replyBytes = ByteArray(replyLen)
            pipe.readFully(replyBytes)
            String(replyBytes, StandardCharsets.UTF_8)
        } catch (_: Exception) {
            null
        } finally {
            deadline.cancel(false)
            activeConnections?.remove(handle)
            runCatching { pipeRef.getAndSet(null)?.close() }
            Thread.interrupted()
        }
    }
}
