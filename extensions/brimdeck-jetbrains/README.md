# BrimDeck JetBrains Platform Companion Plugin

Lightweight IntelliJ Platform companion plugin targeting **IntelliJ IDEA, PyCharm, WebStorm, GoLand, Rider, CLion, RustRover, and Android Studio**.

## Capabilities & Boundaries
- Uses only public IntelliJ Platform APIs (`ProjectActivity`, `ToolWindowManagerListener`, `ApplicationNamesInfo`).
- Reports verified project/workspace/host metadata and read-only Junie / AI Assistant tool-window activity over BrimDeck's local Windows Named Pipe (`SourceKind = "extension"`, `ReadOnly = true`).
- Never fabricates unauthorized approval actions; real approval actions for JetBrains Junie flow through ACP / native CLI hooks (`brim hook acp`).

## Build (Requires JDK 17+ and Gradle)
```bash
gradle buildPlugin
```
> Note: On machines without JDK 17 / Gradle installed, this plugin is delivered as source and marked "Implemented, pending JDK/Gradle build verification" in the BrimDeck compatibility matrix.
