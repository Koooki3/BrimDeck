package dev.brimdeck.jetbrains

import com.intellij.openapi.application.ApplicationManager
import com.intellij.openapi.application.ApplicationNamesInfo
import com.intellij.openapi.project.Project
import com.intellij.openapi.startup.ProjectActivity
import com.intellij.openapi.util.Disposer
import com.intellij.openapi.wm.ToolWindowManager
import com.intellij.openapi.wm.ex.ToolWindowManagerListener
import java.util.concurrent.TimeUnit
import java.util.concurrent.atomic.AtomicLong

/**
 * Observes public JetBrains Platform project lifecycle and AI tool window state (Junie / AI Assistant)
 * and reports strictly read-only extension metadata (sourceKind="extension", readOnly=true) to local BrimDeck.
 */
class BrimDeckProjectActivity : ProjectActivity {
    private val seq = AtomicLong(0)

    override suspend fun execute(project: Project) {
        val hostApp = classifyHostApp(ApplicationNamesInfo.getInstance().productName)
        val pipePath = resolveWindowsPipe() ?: return
        val sessionId = "jb-$hostApp-${project.locationHash}"
        val registry = BrimDeckPipeClient.ConnectionRegistry()

        Disposer.register(project) {
            registry.disposeAll()
        }

        reportAsync(pipePath, hostApp, project, sessionId, "started", null, registry)

        project.messageBus.connect(project).subscribe(
            ToolWindowManagerListener.TOPIC,
            object : ToolWindowManagerListener {
                override fun stateChanged(toolWindowManager: ToolWindowManager) {
                    val activeId = toolWindowManager.activeToolWindowId ?: return
                    if (isAiToolWindow(activeId)) {
                        reportAsync(pipePath, hostApp, project, sessionId, "idle", activeId, registry)
                    }
                }
            }
        )
    }

    private fun reportAsync(
        pipePath: String,
        hostApp: String,
        project: Project,
        sessionId: String,
        state: String,
        tool: String?,
        registry: BrimDeckPipeClient.ConnectionRegistry
    ) {
        if (project.isDisposed) return
        val slot = registry.reserveTaskSlot() ?: return
        val n = seq.incrementAndGet()
        val workspace = jsonEscape(project.basePath ?: "")
        val name = jsonEscape(project.name)
        val fullName = jsonEscape(ApplicationNamesInfo.getInstance().fullProductName)
        val toolField = if (tool != null) ",\"activeTool\":\"${jsonEscape(tool)}\"" else ""
        val payload = "{\"version\":1,\"type\":\"agent\",\"eventId\":\"jb-${jsonEscape(project.locationHash)}-$n\",\"seq\":$n," +
            "\"appId\":\"${jsonEscape(hostApp)}\",\"appName\":\"$fullName\"," +
            "\"session\":\"${jsonEscape(sessionId)}\",\"state\":\"${jsonEscape(state)}\",\"context\":\"$name\",\"workspace\":\"$workspace\"," +
            "\"hostApp\":\"${jsonEscape(hostApp)}\",\"hostPid\":${ProcessHandle.current().pid()},\"sourceKind\":\"extension\",\"readOnly\":true$toolField}"

        val future = try {
            ApplicationManager.getApplication().executeOnPooledThread {
                try {
                    if (!registry.isDisposed() && !project.isDisposed) {
                        BrimDeckPipeClient.sendFrame(pipePath, payload, registry = registry)
                    }
                } finally {
                    registry.finishTaskSlot(slot)
                }
            }
        } catch (ex: Throwable) {
            registry.finishTaskSlot(slot)
            throw ex
        }
        registry.attachTaskFuture(slot, future)
        if (project.isDisposed) {
            registry.disposeAll()
        }
    }

    companion object {
        fun jsonEscape(value: String): String {
            val sb = StringBuilder(value.length + 8)
            for (ch in value) {
                when (ch) {
                    '\\' -> sb.append("\\\\")
                    '"' -> sb.append("\\\"")
                    '\n' -> sb.append("\\n")
                    '\r' -> sb.append("\\r")
                    '\t' -> sb.append("\\t")
                    else -> if (ch.code < 0x20) sb.append("\\u%04x".format(ch.code)) else sb.append(ch)
                }
            }
            return sb.toString()
        }

        fun classifyHostApp(productName: String): String {
            val n = productName.lowercase()
            return when {
                "pycharm" in n -> "pycharm"
                "webstorm" in n -> "webstorm"
                "goland" in n -> "goland"
                "rider" in n -> "rider"
                "clion" in n -> "clion"
                "rustrover" in n -> "rustrover"
                "android" in n -> "android-studio"
                else -> "idea"
            }
        }

        fun isAiToolWindow(id: String): Boolean {
            val low = id.lowercase()
            return "junie" in low || "ai assistant" in low || "aichat" in low || "copilot" in low
        }

        private fun resolveWindowsPipe(): String? {
            if (!System.getProperty("os.name", "").lowercase().contains("win")) return null
            return try {
                val proc = ProcessBuilder(
                    "powershell.exe", "-NoProfile", "-NonInteractive", "-Command",
                    "\$p=[Diagnostics.Process]::GetCurrentProcess().SessionId;\$s=[Security.Principal.WindowsIdentity]::GetCurrent().User.Value;Write-Output \"\$p|\$s\""
                ).redirectErrorStream(true).start()
                if (!proc.waitFor(3, TimeUnit.SECONDS)) {
                    proc.destroyForcibly()
                    return null
                }
                val text = proc.inputStream.bufferedReader().readText().trim()
                val parts = text.split("|")
                if (parts.size == 2) "\\\\.\\pipe\\" + BrimDeckPipeClient.computePipeName(parts[0].toInt(), parts[1]) else null
            } catch (_: Exception) {
                null
            }
        }
    }
}
