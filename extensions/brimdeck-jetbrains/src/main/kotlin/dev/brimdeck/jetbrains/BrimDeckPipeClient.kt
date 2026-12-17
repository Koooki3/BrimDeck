package dev.brimdeck.jetbrains

import java.io.Closeable
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.channels.AsynchronousFileChannel
import java.nio.charset.StandardCharsets
import java.nio.file.Files
import java.nio.file.Path
import java.nio.file.StandardOpenOption
import java.security.MessageDigest
import java.util.concurrent.Executors
import java.util.concurrent.Future
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException
import java.util.concurrent.atomic.AtomicBoolean
import java.util.concurrent.atomic.AtomicReference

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
     * Thread-safe lifecycle registry shared by BrimDeckProjectActivity so disposal and registration are atomic.
     */
    class ConnectionRegistry {
        private val lock = Any()
        private var disposed = false
        private val connections = LinkedHashSet<Closeable>()
        private val tasks = LinkedHashSet<Future<*>>()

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

        fun registerTask(task: Future<*>): Boolean {
            synchronized(lock) {
                if (disposed) {
                    runCatching { task.cancel(true) }
                    return false
                }
                tasks.add(task)
                return true
            }
        }

        fun unregisterTask(task: Future<*>) {
            synchronized(lock) { tasks.remove(task) }
        }

        fun disposeAll() {
            val connsSnapshot: List<Closeable>
            val tasksSnapshot: List<Future<*>>
            synchronized(lock) {
                if (disposed) return
                disposed = true
                connsSnapshot = connections.toList()
                tasksSnapshot = tasks.toList()
                connections.clear()
                tasks.clear()
            }
            for (conn in connsSnapshot) runCatching { conn.close() }
            for (task in tasksSnapshot) runCatching { task.cancel(true) }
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

        val path = Path.of(pipePath)
        if (!Files.exists(path)) return null

        val deadlineNs = System.nanoTime() + TimeUnit.MILLISECONDS.toNanos(timeoutMs.coerceAtLeast(100L))
        val channelRef = AtomicReference<AsynchronousFileChannel?>()
        val pendingIo = AtomicReference<Future<Int>?>()
        val openTaskRef = AtomicReference<Future<AsynchronousFileChannel>?>()
        val cancelled = AtomicBoolean(false)

        val handle = Closeable {
            cancelled.set(true)
            runCatching { openTaskRef.getAndSet(null)?.cancel(true) }
            runCatching { pendingIo.getAndSet(null)?.cancel(true) }
            // Closing an AsynchronousFileChannel cancels pending overlapped I/O via CancelIoEx on Windows.
            runCatching { channelRef.getAndSet(null)?.close() }
        }

        if (registry != null && !registry.registerConnection(handle)) return null

        return try {
            val openFuture = openExecutor.submit<AsynchronousFileChannel> {
                val ch = AsynchronousFileChannel.open(path, StandardOpenOption.READ, StandardOpenOption.WRITE)
                if (cancelled.get()) {
                    runCatching { ch.close() }
                    throw InterruptedException("Pipe send cancelled")
                }
                ch
            }
            openTaskRef.set(openFuture)

            val openRemaining = remainingMs(deadlineNs)
            if (openRemaining <= 0L || cancelled.get()) {
                handle.close()
                return null
            }

            val channel = try {
                openFuture.get(openRemaining, TimeUnit.MILLISECONDS)
            } catch (_: TimeoutException) {
                handle.close()
                return null
            } finally {
                openTaskRef.set(null)
            }

            if (!channelRef.compareAndSet(null, channel) || cancelled.get()) {
                runCatching { channel.close() }
                return null
            }

            val frame = ByteBuffer.allocate(4 + bytes.size).order(ByteOrder.LITTLE_ENDIAN)
            frame.putInt(bytes.size)
            frame.put(bytes)
            frame.flip()
            if (!writeFully(channel, frame, deadlineNs, pendingIo, cancelled)) return null

            val replyHeader = ByteBuffer.allocate(4).order(ByteOrder.LITTLE_ENDIAN)
            if (!readFully(channel, replyHeader, deadlineNs, pendingIo, cancelled)) return null
            replyHeader.flip()
            val replyLen = replyHeader.int
            if (replyLen !in 1..MAX_FRAME) return null

            val replyBuf = ByteBuffer.allocate(replyLen)
            if (!readFully(channel, replyBuf, deadlineNs, pendingIo, cancelled)) return null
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
        pendingIo: AtomicReference<Future<Int>?>,
        cancelled: AtomicBoolean
    ): Boolean {
        while (buf.hasRemaining()) {
            val left = remainingMs(deadlineNs)
            if (left <= 0L || cancelled.get()) return false
            val f = channel.write(buf, 0L)
            pendingIo.set(f)
            val n = try {
                f.get(left, TimeUnit.MILLISECONDS)
            } catch (_: TimeoutException) {
                f.cancel(true)
                return false
            } finally {
                pendingIo.compareAndSet(f, null)
            }
            if (n <= 0) return false
        }
        return true
    }

    private fun readFully(
        channel: AsynchronousFileChannel,
        buf: ByteBuffer,
        deadlineNs: Long,
        pendingIo: AtomicReference<Future<Int>?>,
        cancelled: AtomicBoolean
    ): Boolean {
        while (buf.hasRemaining()) {
            val left = remainingMs(deadlineNs)
            if (left <= 0L || cancelled.get()) return false
            val f = channel.read(buf, 0L)
            pendingIo.set(f)
            val n = try {
                f.get(left, TimeUnit.MILLISECONDS)
            } catch (_: TimeoutException) {
                f.cancel(true)
                return false
            } finally {
                pendingIo.compareAndSet(f, null)
            }
            if (n < 0) return false
        }
        return true
    }
}
