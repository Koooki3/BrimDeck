"use strict";

const KNOWN_AI_EXTENSIONS = [
  { id: "github.copilot-chat", harness: "copilot", name: "GitHub Copilot" },
  { id: "anthropic.claude-code", harness: "claude", name: "Claude Code" },
  { id: "openai.chatgpt", harness: "codex", name: "Codex" },
  { id: "saoudrizwan.claude-dev", harness: "cline", name: "Cline" },
  { id: "rooveterinaryinc.roo-cline", harness: "roo-code", name: "Roo Code" },
  { id: "kilocode.kilo-code", harness: "kilo-code", name: "Kilo Code" },
  { id: "continue.continue", harness: "continue", name: "Continue" },
  { id: "augment.vscode-augment", harness: "augment", name: "Augment Code" }
];

/**
 * Classifies VS Code-family host app name into BrimDeck's canonical HostApp id.
 * @param {string} appName
 * @returns {string}
 */
function classifyHostApp(appName) {
  const n = String(appName || "").toLowerCase();
  if (n.includes("antigravity")) return "antigravity";
  if (n.includes("cursor")) return "cursor";
  if (n.includes("windsurf")) return "windsurf";
  if (n.includes("trae cn")) return "trae-cn";
  if (n.includes("trae")) return "trae";
  if (n.includes("positron")) return "positron";
  if (n.includes("vscodium")) return "vscodium";
  if (n.includes("insiders")) return "vscode-insiders";
  return "vscode";
}

/**
 * Maps vscode.env.remoteName and authority into BrimDeck's Environment + RemoteHost/Distro fields.
 * @param {string | undefined} remoteName
 * @param {string | undefined} authority
 * @returns {{ env: string, distro?: string, remoteHost?: string }}
 */
function classifyEnvironment(remoteName, authority) {
  const r = String(remoteName || "").toLowerCase();
  const auth = String(authority || "");
  if (r === "wsl") {
    const distro = auth.startsWith("wsl+") ? auth.slice(4) : undefined;
    return { env: "wsl", distro: distro || undefined };
  }
  if (r === "ssh-remote") {
    const host = auth.startsWith("ssh-remote+") ? auth.slice(11) : undefined;
    return { env: "ssh", remoteHost: host || "ssh" };
  }
  if (r === "dev-container" || r === "attached-container") {
    return { env: "container", remoteHost: auth || r };
  }
  return { env: "windows" };
}

/**
 * Strips usernames from local file paths for sanitized diagnostic reports.
 * @param {string} text
 * @returns {string}
 */
function sanitizePath(text) {
  return String(text || "").replace(/([A-Za-z]:\\Users\\|\/home\/|\/Users\/)[^\\/"'\r\n]+/gi, "$1<user>");
}

module.exports = {
  KNOWN_AI_EXTENSIONS,
  classifyHostApp,
  classifyEnvironment,
  sanitizePath
};
