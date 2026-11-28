# Yosuga

[日本語](README.ja.md)

Yosuga is a Windows application for managing structured collections.

Use the .NET 10 SDK and Node.js 22.12+ (22.x) or 24+. Run the following from the repository root in PowerShell. Build the Web UI first, because the server build includes its output.

```powershell
npm.cmd --prefix web/Yosuga.WebUI ci
npm.cmd --prefix web/Yosuga.WebUI run build
dotnet restore Yosuga.sln --locked-mode
dotnet test Yosuga.sln -c Release --no-restore
```

The Web UI build writes to `web/Yosuga.WebUI/dist`, which is copied to the `webui` folder in the server output. An installed server serves it at `http://127.0.0.1:<port>/`. The UI creates, edits, deletes and reorders Collections, manages Fields and options, edits cells in place, and provides keyword search, filters, sorting, paging, and saved column visibility, order and width.

To work on the Web UI alone, point `YOSUGA_SERVER` at a running server (default `http://127.0.0.1:18765`) and run `npm.cmd --prefix web/Yosuga.WebUI run dev`.

In a Windows installation, the server listens on `127.0.0.1` at the configured port. The Web API uses `/api/v1` and MCP Streamable HTTP uses `/mcp`. Both operate on the same SQLite data. [Operations and JSON Schema](src/Yosuga.Server/Api/api-v1.schema.json)

The Windows CLI starts, stops, restarts, pauses, resumes, and checks the server. MCP registration uses `bin/Yosuga.StdioProxy.exe` from the installation and updates the user configuration for Codex and Claude Code. An existing `yosuga` registration with a different command is reported as a conflict.
