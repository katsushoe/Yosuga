# Configuration

[日本語](CONFIG.ja.md)

This page describes the files Yosuga reads and writes in its installation folder and the one setting you can change.

## Configuration Directory

All files are under the installation folder (default `%LOCALAPPDATA%\Yosuga`, written `<install folder>` below).

| Path | Contents |
| --- | --- |
| `config\settings.json` | User settings (this page) |
| `config\install-state.json` | Internal state: installation ID, database identity, active version and update stage. Do not edit it; use `yosuga restore` and `yosuga update recover` instead |
| `config\release-public-key.pem` | Public key used to verify update packages |
| `config\update.lock` | Lock file used while an update, restore or recovery runs |
| `data\yosuga.db` | Your data (SQLite). `yosuga.db-wal` and `yosuga.db-shm` may exist next to it while the server runs |
| `data\restore-*` | Database and state set aside by `yosuga restore` |
| `logs` | Tray and server logs (`tray-<date>.log`, `server-<date>.log`; dates and times in UTC). They record errors and each start and exit with its reason; a start without an exit means that the process was terminated from outside. `*.log` files older than 30 days are deleted when the Tray starts |
| `app\<version>` | Program files of the installed versions (the current and the previous one) |
| `bin` | `yosuga.cmd` and `Yosuga.StdioProxy.exe` (the command and the MCP launcher) |

The uninstaller keeps `config`, `data` and `logs`.

## File Generation

| File | Created by |
| --- | --- |
| `config\settings.json` | The server, with the default port, when it starts and the file does not exist. You may edit it afterwards |
| `config\install-state.json` | The server at the first start, then updates and restore. Program-created; not for editing |
| `config\release-public-key.pem` | The installer |
| `data\yosuga.db` | The server at the first start, when neither the database nor the state file exists. Yosuga never creates an empty database to replace a lost one |
| `logs\*` | The Tray and the server |

## Main Settings

`settings.json` is a JSON object. Unknown keys are ignored.

| Key | Type | Required | Default | Description |
| --- | --- | --- | --- | --- |
| [`server`](#server) | object | Yes | — | Server settings |
| [`server.port`](#serverport) | integer | Yes | `18765` | TCP port on `127.0.0.1` for the management screen, the Web API and MCP |

### server

Groups the server settings. Child keys: [`server.port`](#serverport).

- Required: yes, when the file exists. A file without `server` is `CONFIG_INVALID`.
- Type: object.

### server.port

The TCP port the server listens on, on `127.0.0.1` only. The management screen is `http://127.0.0.1:<port>/`, the Web API `http://127.0.0.1:<port>/api/v1`, MCP `http://127.0.0.1:<port>/mcp`.

- Required: yes, when the file exists.
- Type: integer.
- Default: `18765`, written by the server when `settings.json` does not exist.
- When omitted or invalid (missing, not an integer, outside 1–65535, or the file is not valid JSON): the server does not start and reports `CONFIG_INVALID`. The Tray explains the cause and offers to open the file.
- When the port is in use by another program or reserved by Windows: the server does not start and reports `PORT_IN_USE`. Choose another port.
- Range: 1–65535. Prefer a port above 1024 that no other program uses.
- Takes effect: at the next server start. Run `yosuga server restart` (or 停止 then 起動 in the Tray) after changing it.
- Related: the MCP launcher reads the port from this file each time a client connects, so MCP registrations do not need to change.
- Security: the server listens on `127.0.0.1` only; changing the port does not expose it to the network.

Example:

```json
{
  "server": {
    "port": 18765
  }
}
```

## Profile Settings

Yosuga has no profiles. One installation serves one Windows user, and only one Yosuga server runs per Windows user at a time.

## Samples

Use port 18800:

```json
{
  "server": {
    "port": 18800
  }
}
```

After saving:

```powershell
yosuga server restart
yosuga server status
```

The second command prints `"state":"Running"` when the server runs on the new port.
