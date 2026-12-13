"use strict";

const vscode = require("vscode");
const { resolveEndpoint, sendFrame } = require("./lib/pipe");
const { KNOWN_AI_EXTENSIONS, classifyHostApp, classifyEnvironment, sanitizePath } = require("./lib/host");

let cachedEndpoint = null;
let seq = 0;

function getEndpoint() {
  if (!cachedEndpoint) cachedEndpoint = resolveEndpoint();
  return cachedEndpoint;
}

function getWorkspacePath() {
  const cfg = vscode.workspace.getConfiguration("brimdeck.bridge");
  if (!cfg.get("reportWorkspacePath", true)) return undefined;
  const first = vscode.workspace.workspaceFolders && vscode.workspace.workspaceFolders[0];
  return first ? first.uri.fsPath : undefined;
}

function detectInstalledAiExtensions() {
  return KNOWN_AI_EXTENSIONS.filter((item) => Boolean(vscode.extensions.getExtension(item.id)));
}

function buildContextReport(state = "idle") {
  const hostApp = classifyHostApp(vscode.env.appName);
  const envInfo = classifyEnvironment(vscode.env.remoteName, vscode.env.remoteAuthority);
  const workspace = getWorkspacePath();
  const project = workspace ? workspace.replace(/[\\/]+$/, "").split(/[\\/]/).pop() : undefined;
  const sessionId = `ide-${hostApp}-${vscode.env.sessionId}`;
  seq += 1;
  return {
    type: "agent",
    eventId: `vsc-${vscode.env.sessionId}-${seq}`,
    seq,
    appId: hostApp,
    appName: vscode.env.appName || "VS Code",
    session: sessionId,
    state,
    context: project,
    workspace,
    env: envInfo.env,
    distro: envInfo.distro,
    remoteHost: envInfo.remoteHost,
    hostApp,
    sourceKind: "extension",
    readOnly: true,
    createdAt: new Date().toISOString()
  };
}

async function reportSafely(state) {
  const cfg = vscode.workspace.getConfiguration("brimdeck.bridge");
  if (!cfg.get("enabled", true)) return;
  const endpoint = getEndpoint();
  if (!endpoint) return;
  try {
    await sendFrame(endpoint, buildContextReport(state), 1500);
  } catch {
    // BrimDeck may not be running; never disturb the IDE user with modal errors.
  }
}

function activate(context) {
  context.subscriptions.push(
    vscode.commands.registerCommand("brimdeck.testConnection", async () => {
      const endpoint = getEndpoint();
      if (!endpoint) {
        vscode.window.showWarningMessage("BrimDeck Bridge: Could not resolve local IPC endpoint.");
        return;
      }
      try {
        const reply = await sendFrame(endpoint, { type: "status", eventId: `ping-${Date.now()}` }, 2000);
        if (reply && reply.result === "accepted") {
          vscode.window.showInformationMessage(`BrimDeck Bridge connected: ${reply.detail || "OK"}`);
        } else {
          vscode.window.showWarningMessage(`BrimDeck Bridge replied: ${reply && reply.result ? reply.result : "unknown"}${reply && reply.detail ? ` (${reply.detail})` : ""}`);
        }
      } catch (err) {
        vscode.window.showWarningMessage(`BrimDeck Bridge could not reach BrimDeck (${err.message}).`);
      }
    }),
    vscode.commands.registerCommand("brimdeck.copyDiagnostics", async () => {
      const envInfo = classifyEnvironment(vscode.env.remoteName, vscode.env.remoteAuthority);
      const diag = {
        bridgeVersion: "1.0.0",
        hostApp: classifyHostApp(vscode.env.appName),
        appName: vscode.env.appName,
        vscodeVersion: vscode.version,
        environment: envInfo,
        workspace: sanitizePath(getWorkspacePath() || ""),
        endpointResolved: Boolean(getEndpoint()),
        detectedAiExtensions: detectInstalledAiExtensions().map((x) => x.id)
      };
      await vscode.env.clipboard.writeText(JSON.stringify(diag, null, 2));
      vscode.window.showInformationMessage("BrimDeck Bridge: Sanitized diagnostics copied to clipboard.");
    }),
    vscode.window.onDidChangeWindowState((e) => {
      if (e.focused) void reportSafely("idle");
    }),
    vscode.workspace.onDidChangeWorkspaceFolders(() => {
      void reportSafely("idle");
    })
  );

  void reportSafely("started");
}

function deactivate() {
  cachedEndpoint = null;
}

module.exports = { activate, deactivate };
