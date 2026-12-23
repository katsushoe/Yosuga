# Yosuga

[日本語](README.ja.md)

Yosuga is a Windows app for keeping structured data: collections of records with typed fields. You edit the data in a browser-based screen, and AI clients such as Claude Code and Codex read and write the same data through MCP. Everything runs on your PC for your Windows user only; the server listens on `127.0.0.1` and stores the data in one SQLite file.

## Getting Started

1. Run `Yosuga-<version>-win-x64.msi` and keep the two options "Start Yosuga when I sign in" and "Add Yosuga to my user PATH" selected.
2. When setup finishes, the Yosuga icon appears in the notification area of the taskbar and the server starts. A green dot on the icon means it is running.
3. Right-click the icon and choose **管理画面を開く** (Open management screen), or double-click the icon. The screen opens at `http://127.0.0.1:18765/`.
4. Add a collection, add fields, then add and edit records directly in the table.
5. To let Claude Code or Codex use the data, open a new PowerShell window and run `yosuga mcp install all`. See [MCP Setup](MCP_SETUP.md).

## Installation

### Installer

Requirements: Windows 10 or 11 (x64). No administrator rights are needed; Yosuga installs for the current Windows user.

| Item | Value |
| --- | --- |
| Default folder | `%LOCALAPPDATA%\Yosuga` (you can choose another folder in setup) |
| Start menu | `Yosuga` |
| Option "Start Yosuga when I sign in" | Registers a Task Scheduler task `Yosuga-<your SID>` that starts Yosuga when you sign in to Windows. To turn it off later, disable that task in Task Scheduler |
| Option "Add Yosuga to my user PATH" | Adds `<install folder>\bin` to your user `PATH`, so `yosuga` works in new terminals |

To move to a newer version, use the Tray update menu (see [Updates](#updates)), or run the MSI of the newer version: it stops Yosuga, replaces the program files in the same folder and keeps your choices for the two options. Installing an older MSI over a newer one is refused.

For an unattended installation, run `msiexec /i Yosuga-<version>-win-x64.msi /qn`. Optional properties: `INSTALLFOLDER=<folder>` (first installation only), `YOSUGA_STARTUP=0` and `YOSUGA_PATH=0` to turn the options off.

Uninstall from Windows **Settings > Apps > Installed apps > Yosuga > Uninstall**. The uninstaller stops Yosuga first and removes the program files (including versions added by Tray updates), the shortcut, the sign-in registration and the `PATH` entry it added. It keeps `data` (your database), `config` and `logs`, so a later installation into the same folder continues with the same data. Delete those folders yourself only if you want to remove the data permanently.

### Binary Archive

The release ZIP files (`Yosuga-<version>-win-x64.zip`) are update packages for the Tray update function. They are not a standalone installation; install with the MSI.

### Source Build

Requirements: .NET 10 SDK, and Node.js 22.12 or later in the 22 series, or 24 or later. Run in PowerShell at the repository root. Build the Web UI first, because the server build copies its output.

```powershell
npm.cmd --prefix web/Yosuga.WebUI ci
npm.cmd --prefix web/Yosuga.WebUI run build
dotnet restore Yosuga.sln --locked-mode
dotnet test Yosuga.sln -c Release --no-restore
```

The Web UI is written to `web/Yosuga.WebUI/dist` and copied to the `webui` folder of the server output. To work on the Web UI alone, point `YOSUGA_SERVER` at a running server (default `http://127.0.0.1:18765`) and run `npm.cmd --prefix web/Yosuga.WebUI run dev`.

## Configuration

The only setting is the server port, `server.port` in `<install folder>\config\settings.json` (default `18765`). Choose **設定** (Settings) in the Tray menu to open the file. See [Configuration](CONFIG.md).

## Usage

### Tray menu

| Menu item | What it does |
| --- | --- |
| 管理画面を開く (Open management screen) | Opens the screen in your default browser |
| ログフォルダーを開く (Open log folder) | Opens `<install folder>\logs` |
| 設定 (Settings) | Opens `config\settings.json` |
| 更新を確認 / 更新をダウンロード / 更新を適用 (Check / Download / Apply update) | See [Updates](#updates) |
| バージョン情報 (About) | Shows the installed version |
| サーバー (Server) | Shows the state and offers 状態を確認 (Check status), 起動 (Start), 停止 (Stop), 一時停止 (Pause) and 再開 (Resume) |
| 終了 (Exit) | Closes the Tray. The server keeps running until you stop it |

The dot on the icon and the 状態 (State) line show the server state: green 稼働中 (Running); yellow 一時停止中 (Paused), 起動中 (Starting) or 別のフォルダーのYosugaが起動中 (Yosuga from another folder is running); red エラー (Error); gray 停止中 (Stopped). While Paused, the management screen and the Web API keep working, and MCP tool calls are refused with `SERVER_PAUSED`. If the server stops unexpectedly, the Tray restarts it; after three crashes within five minutes it stops trying and shows Error.

### Command line

The `yosuga` command controls the server, MCP registration, backup and restore. See [Commands](COMMANDS.md).

```powershell
yosuga server status
```

### Backup and restore

Yosuga has no automatic backup. Back up regularly:

```powershell
yosuga server stop
yosuga backup "$env:USERPROFILE\Documents\Yosuga backups"
yosuga server start
```

To go back to a backup, or to move your data to another PC, stop the server and run `yosuga restore <backup file>`. The previous database is kept in `<install folder>\data\restore-*`. See [Commands](COMMANDS.md#yosuga-restore) and [Recovery](COMMANDS.md#recovery).

### Updates

The Tray checks GitHub Releases for a newer version once when it starts. Choose **更新を確認** to check again, **更新をダウンロード** to download and verify the package (SHA-256 and publisher signature), and **更新を適用** to install it. Applying stops the server, switches to the new version and starts it again in the same state (Running, Paused or Stopped). If the new version fails to start and the database is still readable by the previous version, Yosuga switches back automatically. If an update fails and cannot switch back, run `yosuga update recover`.

## Documentation

- [Configuration](CONFIG.md)
- [Commands](COMMANDS.md)
- [MCP Setup](MCP_SETUP.md)
- [Web API operations and JSON Schema](src/Yosuga.Server/Api/api-v1.schema.json)

## Security

- The server accepts connections only on `127.0.0.1`, only with the matching `Host`, and rejects browser requests from other origins.
- The control channel used by the Tray and the `yosuga` command accepts only your Windows user, in any of your sign-in sessions, and refuses network clients.
- There is no login and no encryption of the database file. Anyone who can sign in as your Windows user can read the data. Keep backups in a folder only you can access.

## License

Yosuga is released under the [MIT License](LICENSE).
