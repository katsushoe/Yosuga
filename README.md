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
