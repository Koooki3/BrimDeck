package dev.brimdeck.jetbrains

import java.io.Closeable
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.channels.AsynchronousFileChannel
import java.nio.charset.StandardCharsets
import java.nio.file.Path
import java.nio.file.StandardOpenOption
import java.security.MessageDigest
import java.util.concurrent.Executors
import java.util.concurrent.Future
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException

/**
 * Minimal local Named Pipe client speaking BrimDeck's 4-byte little-endian length-prefixed UTF-8 JSON frame protocol.
 * Zero external network sockets; uses AsynchronousFileChannel (Win32 FILE_FLAG_OVERLAPPED / IOCP) so read/write
 * operations enforce real deadlines and cancel cleanly via channel closure (CancelIoEx) on timeout or project disposal.
 */
object BrimDeckPipeClient {
    private const val MAX_FRAME = 64 * 1024
    private const val DEFAULT_TIMEOUT_MS = 3000L

    private val openExecutor = Executors.newCachedThreadPool { runnable ->
        Thread(runnable, "BrimDeck-PipeOpen").apply { isDaemon = true }
    }

    /**
     * Thread-safe lifecycle registry shared by BrimDeckProjectActivity so disposal, connection registration,
     * and pooled task slot registration/unregistration are strictly atomic with zero leaked handles or futures.
     */
    class ConnectionRegistry {
        private val lock = Any()
        private var disposed = false
        private val connections = LinkedHashSet<Closeable>()
        private val tasks = LinkedHashSet<TaskSlot>()

        class TaskSlot {
            internal var future: Future<*>? = null
            internal var finished: Boolean = false
        }

        fun isDisposed(): Boolean = synchronized(lock) { disposed }

        fun registerConnection(handle: Closeable): Boolean {
            synchronized(lock) {
                if (disposed) {
                    runCatching { handle.close() }
                    return false
                }
                connections.add(handle)
                return true
            }
        }

        fun unregisterConnection(handle: Closeable) {
            synchronized(lock) { connections.remove(handle) }
        }

        // Reserves a TaskSlot before task submission so fast-completing tasks can never unregister before registration.
        fun reserveTaskSlot(): TaskSlot? {
            synchronized(lock) {
                if (disposed) return null
                val slot = TaskSlot()
                tasks.add(slot)
                return slot
            }
        }

        fun attachTaskFuture(slot: TaskSlot, future: Future<*>) {
            val cancelNow = synchronized(lock) {
                slot.future = future
                if (disposed) {
                    tasks.remove(slot)
                    true
                } else if (slot.finished) {
                    tasks.remove(slot)
                    false
                } else {
                    false
                }
            }
            if (cancelNow) runCatching { future.cancel(true) }
        }

        fun finishTaskSlot(slot: TaskSlot) {
            synchronized(lock) {
                slot.finished = true
                tasks.remove(slot)
            }
        }

        fun disposeAll() {
            val connsSnapshot: List<Closeable>
            val futuresSnapshot: List<Future<*>>
            synchronized(lock) {
                if (disposed) return
                disposed = true
                connsSnapshot = connections.toList()
                futuresSnapshot = tasks.mapNotNull { it.future }
                connections.clear()
                tasks.clear()
            }
            for (conn in connsSnapshot) runCatching { conn.close() }
            for (task in futuresSnapshot) runCatching { task.cancel(true) }
        }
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
        registry: ConnectionRegistry? = null
    ): String? {
        val bytes = jsonPayload.toByteArray(StandardCharsets.UTF_8)
        if (bytes.size > MAX_FRAME) return null

        val deadlineNs = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(timeoutMs.coerceAtLeast(100L))
        val stateLock = Any()
        var cancelled = false
        var channel: AsynchronousFileChannel? = null
        var pendingIo: Future<Int>? = null
        var openTask: Future<AsynchronousFileChannel?>? = null

        val handle = Closeable {
            val chToClose: AsynchronousFileChannel?
            val ioToCancel: Future<Int>?
            val openToCancel: Future<AsynchronousFileChannel?>?
            synchronized(stateLock) {
                cancelled = true
                chToClose = channel
                channel = null
                ioToCancel = pendingIo
                pendingIo = null
                openToCancel = openTask
                openTask = null
            }
            runCatching { openToCancel?.cancel(true) }
            runCatching { ioToCancel?.cancel(true) }
            // Closing an AsynchronousFileChannel cancels pending overlapped I/O via CancelIoEx on Windows.
            runCatching { chToClose?.close() }
        }

        if (registry != null && !registry.registerConnection(handle)) return null

        return try {
            val path = Path.of(pipePath)
            val openFuture = openExecutor.submit<AsynchronousFileChannel?> {
                if (synchronized(stateLock) { cancelled }) return@submit null
                val opened = AsynchronousFileChannel.open(path, StandardOpenOption.READ, StandardOpenOption.WRITE)
                // Atomic ownership handoff: if cancelled won before handoff, close immediately so no handle can leak.
                val accepted = synchronized(stateLock) {
                    if (cancelled) {
                        false
                    } else {
                        channel = opened
                        true
                    }
                }
                if (!accepted) {
                    runCatching { opened.close() }
                    return@submit null
                }
                opened
            }
            val shouldCancelOpen = synchronized(stateLock) {
                if (cancelled) {
                    true
                } else {
                    openTask = openFuture
                    false
                }
            }
            if (shouldCancelOpen) {
                runCatching { openFuture.cancel(true) }
                return null
            }

            val openRemaining = remainingMs(deadlineNs)
            if (openRemaining <= 0L) {
                handle.close()
                return null
            }

            val activeChannel = try {
                openFuture.get(openRemaining, TimeUnit.MILLISECONDS)
            } catch (_: TimeoutException) {
                handle.close()
                return null
            } finally {
                synchronized(stateLock) { if (openTask === openFuture) openTask = null }
            } ?: return null

            val frame = ByteBuffer.allocate(4 + bytes.size).order(ByteOrder.LITTLE_ENDIAN)
            frame.putInt(bytes.size)
            frame.put(bytes)
            frame.flip()
            if (!writeFully(activeChannel, frame, deadlineNs, stateLock, { cancelled }, { f -> synchronized(stateLock) { pendingIo = f } })) return null

            val replyHeader = ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN)
            if (!readFully(activeChannel, replyHeader, deadlineNs, stateLock, { cancelled }, { f -> synchronized(stateLock) { pendingIo = f } })) return null
            replyHeader.flip()
            val replyLen = replyHeader.int
            if (replyLen !in 1..MAX_FRAME) return null

            val replyBuf = ByteBuffer.allocate(replyLen)
            if (!readFully(activeChannel, replyBuf, deadlineNs, stateLock, { cancelled }, { f -> synchronized(stateLock) { pendingIo = f } })) return null
            String(replyBuf.array(), StandardCharsets.UTF_8)
        } catch (_: Exception) {
            null
        } finally {
            registry?.unregisterConnection(handle)
            handle.close()
        }
    }

    private fun remainingMs(deadlineNs: Long): Long =
        TimeUnit.NANOSECONDS.toMillis(deadlineNs - System.nanoTime())

    private fun writeFully(
        channel: AsynchronousFileChannel,
        buf: ByteBuffer,
        deadlineNs: Long,
        stateLock: Any,
        isCancelled: () -> Boolean,
        setPending: (Future<Int>?) -> Unit
    ): Boolean {
        while (buf.hasRemaining()) {
            val left = remainingMs(deadlineNs)
            if (left <= 0L || synchronized(stateLock) { isCancelled() }) return false
            val f = channel.write(buf, 0L)
            setPending(f)
            val n = try {
                f.get(left, TimeUnit.MILLISECONDS)
            } catch (_: TimeoutException) {
                f.cancel(true)
                return false
            } finally {
                setPending(null)
            }
            if (n <= 0) return false
        }
        return true
    }

    private fun readFully(
        channel: AsynchronousFileChannel,
        buf: ByteBuffer,
        deadlineNs: Long,
        stateLock: Any,
        isCancelled: () -> Boolean,
        setPending: (Future<Int>?) -> Unit
    ): Boolean {
        while (buf.hasRemaining()) {
            val left = remainingMs(deadlineNs)
            if (left <= 0L || synchronized(stateLock) { isCancelled() }) return false
            val f = channel.read(buf, 0L)
            setPending(f)
            val n = try {
                f.get(left, TimeUnit.MILLISECONDS)
            } catch (_: TimeoutException) {
                f.cancel(true)
                return false
            } finally {
                setPending(null)
            }
            if (n < 0) return false
        }
        return true
    }
}
