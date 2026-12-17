package dev.brimdeck.jetbrains

import java.io.RandomAccessFile
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.nio.charset.StandardCharsets
import java.security.MessageDigest

/**
 * Minimal local Named Pipe client speaking BrimDeck's 4-byte little-endian length-prefixed UTF-8 JSON frame protocol.
 * Zero external network sockets; connects strictly to the current user's local BrimDeck pipe.
 */
object BrimDeckPipeClient {
    private const val MAX_FRAME = 64 * 1024

    fun computePipeName(sessionId: Int, userSid: String): String {
        val digest = MessageDigest.getInstance("SHA-256")
            .digest(userSid.toByteArray(StandardCharsets.UTF_8))
            .joinToString("") { "%02x".format(it) }
            .substring(0, 16)
        return "BrimDeck.Notices.$sessionId.$digest"
    }

    fun sendFrame(pipePath: String, jsonPayload: String): String? {
        val bytes = jsonPayload.toByteArray(StandardCharsets.UTF_8)
        if (bytes.size > MAX_FRAME) return null
        return try {
            RandomAccessFile(pipePath, "rw").use { pipe ->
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
            }
        } catch (_: Exception) {
            null
        }
    }
}
