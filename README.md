# Yosuga

[日本語](README.ja.md)

Yosuga is a Windows application for managing structured collections. The development solution includes an ASP.NET Core health endpoint and a React entry point.

Use the .NET 10 SDK and Node.js 22.12+ (22.x) or 24+. Run the following from the repository root in PowerShell.

```powershell
dotnet restore Yosuga.sln --locked-mode
dotnet test Yosuga.sln -c Release --no-restore
npm.cmd --prefix web/Yosuga.WebUI ci
npm.cmd --prefix web/Yosuga.WebUI run build
```

The test checks the server's `GET /healthz` response. The frontend build writes its output to `web/Yosuga.WebUI/dist`.

In a Windows installation, the server listens on `127.0.0.1` at the configured port. The Web API uses `/api/v1` and MCP Streamable HTTP uses `/mcp`. Both operate on the same SQLite data. [Operations and JSON Schema](src/Yosuga.Server/Api/api-v1.schema.json)

The Windows CLI starts, stops, restarts, pauses, resumes, and checks the server. MCP registration uses `bin/Yosuga.StdioProxy.exe` from the installation and updates the user configuration for Codex and Claude Code. An existing `yosuga` registration with a different command is reported as a conflict.
