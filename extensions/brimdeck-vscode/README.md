# BrimDeck VS Code-Family Companion Extension

Lightweight zero-runtime-dependency bridge connecting **VS Code, VS Code Insiders, VSCodium, Cursor, Windsurf, Antigravity, TRAE, TRAE CN, and Positron** (including **Remote-SSH, WSL, and Dev Containers**) to BrimDeck over local IPC without exposing any TCP port.

## Design
- `extensionKind: ["ui", "workspace"]`: in Remote-SSH / WSL / Dev Container windows, the UI host runs on Windows and connects directly to BrimDeck's per-user Named Pipe (`\\.\pipe\BrimDeck.Notices.<sessionId>.<sha256(sid)[..16]>`).
- Strictly sets `SourceKind: "extension"` and `ReadOnly: true` — enriches host IDE, window, workspace, and remote metadata without ever fabricating unauthorized approval buttons.

## Local Test
```bash
node --test test/extension.test.js
```
