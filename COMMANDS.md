# Commands

[日本語](COMMANDS.ja.md)

This page describes the `yosuga` command. It controls the server of your installation, registers Yosuga with MCP clients, and backs up and restores the database. Data itself is edited in the management screen, through the [Web API](src/Yosuga.Server/Api/api-v1.schema.json) or through [MCP](MCP_SETUP.md), not with this command.

`yosuga` is `<install folder>\bin\yosuga.cmd`. It is found in new terminals when the installer option "Add Yosuga to my user PATH" was selected; otherwise run it with its full path.

## Command Groups

| Group | Commands | Description |
| --- | --- | --- |
| [Server control](#server-control) | `server status`, `server start`, `server stop`, `server restart`, `server pause`, `server resume` | Start, stop and inspect the server |
| [MCP registration](#mcp-registration) | `mcp install`, `mcp uninstall`, `mcp status` | Register Yosuga with Claude Code and Codex |
| [Backup and recovery](#backup-and-recovery) | `backup`, `restore`, `update recover` | Copy and restore the database, leave a failed update |

## Common Options

| Option | Description |
| --- | --- |
| `--root <path>` | Installation folder to operate on. Put it before the command, for example `yosuga --root "D:\Yosuga" server status`. Normally omitted: `yosuga.cmd` passes its own installation folder |

Exit codes (the same for every command):

| Code | Meaning |
| --- | --- |
| `0` | Succeeded |
| `1` | Failed. An error code such as `DATABASE_MISSING` is printed to standard error |
| `2` | Unknown command or wrong arguments. The usage text is printed |
| `3` | The server is not running (`server status`, `server pause`, `server resume`, `server restart`) |
| `4` | Timed out waiting for the server to start (`SERVER_START_TIMEOUT`, 60 seconds) |
| `5` | `server start`: the server was already running |
| `6` | Refused in the current state, for example `SERVER_RUNNING`, `UPDATE_IN_PROGRESS`, `UPDATE_RECOVERY_REQUIRED`, `UPDATE_NOT_FAILED`, `SERVER_STOPPING`, `INSTALLATION_CONFLICT`. The code is printed to standard error |

Output: results are JSON on standard output, one object per line. Errors are a single code on standard error. Paths in JSON use escaped backslashes (`\\`).

Only one Yosuga server runs per Windows user. If a server from another installation folder of the same user is running, commands report `INSTALLATION_CONFLICT`.

## Commands

### Server control

[`server status`](#yosuga-server-status) · [`server start`](#yosuga-server-start) · [`server stop`](#yosuga-server-stop) · [`server restart`](#yosuga-server-restart) · [`server pause`](#yosuga-server-pause) · [`server resume`](#yosuga-server-resume)

#### yosuga server status

Shows the server state.

- Syntax: `yosuga server status`
- Arguments: none.
- Processing: asks the running server through the control channel. It does not start the server.
- Return value: `0` with the state as JSON; `3` with no output when the server is not running.
- `data.state` is `Starting`, `Running`, `Paused` or `Stopping`; `data.pid` is the server process ID.

```powershell
yosuga server status
```

```text
{"request_id":"71b5758c-023f-4646-bd45-0c410e499b10","success":true,"data":{"state":"Running","pid":38088},"error":null}
```

#### yosuga server start

Starts the server and waits until it is ready.

- Syntax: `yosuga server start`
- Arguments: none.
- Processing: checks the update state, then starts the server and waits up to 60 seconds for it to answer. It checks the configuration, the database file, the database identity, `PRAGMA quick_check` and pending migrations before the server accepts requests.
- Return value: `0` when the server started (no output); `5` when it was already running; `4` on timeout; `1` with a code when the server could not start, for example `CONFIG_INVALID`, `PORT_IN_USE`, `DATABASE_MISSING`, `DATABASE_STATE_MISMATCH`, `DATABASE_INTEGRITY_FAILED`, `DATABASE_MIGRATION_FAILED`; `6` with `UPDATE_IN_PROGRESS` or `UPDATE_RECOVERY_REQUIRED` during or after an unfinished update. See [Recovery](#recovery).

```powershell
yosuga server start
```

```text
PORT_IN_USE
```

(Shown only when it fails; this example is a port used by another program.)

#### yosuga server stop

Stops the server gracefully.

- Syntax: `yosuga server stop`
- Arguments: none.
- Processing: asks the server to stop. The server finishes the requests in progress, then exits. The command returns once the request is accepted; use `server status` to confirm (exit code `3` means stopped). The Tray does not restart a server that was stopped on purpose.
- Return value: `0` with the server reply as JSON; `0` with no output when the server was not running.

```powershell
yosuga server stop
```

```text
{"request_id":"c84d4dd0-372f-4670-9364-82efd08b21fb","success":true,"data":{"state":"Stopping","pid":27304},"error":null}
```

#### yosuga server restart

Stops the server, waits until it has exited, and starts it again. Use it after changing `config\settings.json`.

- Syntax: `yosuga server restart`
- Arguments: none.
- Return value: `0` when restarted; `3` when the server was not running (use `server start`); otherwise as for `server start`.

```powershell
yosuga server restart
```

#### yosuga server pause

Pauses MCP access. The management screen and the Web API keep working; MCP tool calls other than `get_version` return `SERVER_PAUSED` until you resume.

- Syntax: `yosuga server pause`
- Arguments: none.
- Return value: `0` with the server reply as JSON (`data.state` is `Paused`); `3` when the server is not running.

```powershell
yosuga server pause
```

#### yosuga server resume

Ends a pause.

- Syntax: `yosuga server resume`
- Arguments: none.
- Return value: `0` with the server reply as JSON (`data.state` is `Running`); `3` when the server is not running.

```powershell
yosuga server resume
```

### MCP registration

[`mcp install`](#yosuga-mcp-install) · [`mcp uninstall`](#yosuga-mcp-uninstall) · [`mcp status`](#yosuga-mcp-status)

The commands call the `claude` and `codex` commands found in `PATH` and register a server named `yosuga` in their user settings. Each client is reported on its own line as `{"client":"<client>","status":"<status>"}`:

| Status | Meaning |
| --- | --- |
| `installed` | Yosuga of this installation folder is registered |
| `not_installed` | No `yosuga` entry is registered |
| `conflict` | A `yosuga` entry exists but points to something else. It is not changed |
| `client_not_found` | `claude.exe` or `codex.exe` was not found in `PATH` |
| `failed` | The client command failed or its settings could not be read |

Details of the registered entry: [MCP Setup](MCP_SETUP.md).

#### yosuga mcp install

Registers Yosuga with a client.

- Syntax: `yosuga mcp install <claude|codex|all>`
- Arguments: `claude` (Claude Code, user scope), `codex` (Codex), or `all` (both).
- Processing: registers the stdio server `yosuga` whose command is `<install folder>\bin\Yosuga.StdioProxy.exe` with the arguments `--install-root <install folder>`, then reads the client settings back to confirm. An entry that already points to this installation is left as it is.
- Return value: `0` when every requested client is `installed`; `1` when any is `conflict`, `client_not_found` or `failed`.

```powershell
yosuga mcp install all
```

```text
{"client":"claude","status":"installed"}
{"client":"codex","status":"installed"}
```

#### yosuga mcp uninstall

Removes the registration.

- Syntax: `yosuga mcp uninstall <claude|codex|all>`
- Arguments: as for `mcp install`.
- Processing: removes the `yosuga` entry only when it points to this installation. A `yosuga` entry of another program is reported as `conflict` and kept.
- Return value: `0` when every requested client is `not_installed`; `1` otherwise.

```powershell
yosuga mcp uninstall all
```

```text
{"client":"claude","status":"not_installed"}
{"client":"codex","status":"not_installed"}
```

#### yosuga mcp status

Shows whether Yosuga is registered, without changing anything.

- Syntax: `yosuga mcp status`
- Arguments: none (checks both clients).
- Return value: `0`, or `1` when a client reports `conflict` or `failed`. `client_not_found` does not make it fail.

```powershell
yosuga mcp status
```

```text
{"client":"claude","status":"not_installed"}
{"client":"codex","status":"not_installed"}
```

### Backup and recovery

[`backup`](#yosuga-backup) · [`restore`](#yosuga-restore) · [`update recover`](#yosuga-update-recover) · [Recovery](#recovery)

All three commands need a stopped server. Run `yosuga server stop` first; while they run, the Tray and other commands cannot start the server or change the update state.

#### yosuga backup

Writes a copy of the database to a folder.

- Syntax: `yosuga backup <folder>`
- Arguments: `<folder>` — destination folder, absolute or relative to the current folder. It is created if missing. Quote paths that contain spaces.
- Processing: copies the database with SQLite's backup function into one file `yosuga-<UTC date and time>.db` (for example `yosuga-20261208T052255Z.db`), then checks the copy (`PRAGMA quick_check`, database identity, schema) and counts collections and records. The copy is complete on its own; there are no `-wal`/`-shm` files to copy.
- Return value: `0` with JSON (`path`, `instance_id`, `collections`, `records`); `6` with `SERVER_RUNNING` when the server runs; `1` with `DATABASE_MISSING`, `DATABASE_INTEGRITY_FAILED` or `BACKUP_ALREADY_EXISTS` (a file of the same name exists; wait one second and retry).

```powershell
yosuga server stop
yosuga backup "$env:USERPROFILE\Documents\Yosuga backups"
yosuga server start
```

```text
{"path":"C:\\Users\\you\\Documents\\Yosuga backups\\yosuga-20261208T052255Z.db","instance_id":"0fea7a18-595d-40cd-971a-b62ca2873972","collections":1,"records":2,"set_aside":null,"same_lineage":null}
```

#### yosuga restore

Replaces the database with a backup and starts the server.

- Syntax: `yosuga restore <file.db>`
- Arguments: `<file.db>` — a file written by `yosuga backup` (or a copy of `data\yosuga.db` taken while the server was stopped).
- Processing:
  1. Copies the backup to a temporary file and checks it: it must be a Yosuga database (`RESTORE_SOURCE_INVALID`) and must not be newer than the installed version (`RESTORE_SCHEMA_NEWER`). Nothing is changed when a check fails. The backup file itself is never modified.
  2. Moves the current `data\yosuga.db` (with `-wal`/`-shm`) and a copy of `config\install-state.json` into `data\restore-<UTC date and time>-<id>`.
  3. Puts the checked copy in place. If the backup comes from another installation (another PC, or a reinstallation), it records the backup's database identity so the server accepts it (`same_lineage` is `false`).
  4. Starts the server. A backup from an older version is upgraded when the server starts.
- Return value: `0` with JSON (`path`, `instance_id`, `collections`, `records`, `set_aside`, `same_lineage`) followed by the server start; `6` with `SERVER_RUNNING` or `UPDATE_IN_PROGRESS`; `1` with `RESTORE_SOURCE_MISSING`, `RESTORE_SOURCE_INVALID` or `RESTORE_SCHEMA_NEWER`. If the start fails after the database was replaced, the JSON has already been printed so you know where the previous database is.
- Allowed after a failed update; the update state then returns to normal.
- If restore is interrupted, run the same command again. The first set-aside folder still holds your previous database.

```powershell
yosuga server stop
yosuga restore "$env:USERPROFILE\Documents\Yosuga backups\yosuga-20261208T052255Z.db"
```

```text
{"path":"C:\\Users\\you\\Documents\\Yosuga backups\\yosuga-20261208T052255Z.db","instance_id":"0fea7a18-595d-40cd-971a-b62ca2873972","collections":1,"records":2,"set_aside":"C:\\Users\\you\\AppData\\Local\\Yosuga\\data\\restore-20261208T052307Z-b81c2cfc386f40658362b0ab787d54c2","same_lineage":true}
```

Set-aside folders are not deleted automatically. Delete old ones yourself when you no longer need them.

#### yosuga update recover

Leaves the error state after an update that failed and could not switch back, keeping the current database, and starts the server.

- Syntax: `yosuga update recover`
- Arguments: none.
- Processing: requires the update state to be failed and the running program to be the version recorded as current. Checks the current database (present, `PRAGMA quick_check`, identity, schema known to this version). When the checks pass, it returns the update state to normal, prints the recorded failure and the counts, and starts the server. It never changes the database.
- Return value: `0` with JSON (`version`, `failure`, `instance_id`, `collections`, `records`); `6` with `UPDATE_NOT_FAILED` (no failed update), `SERVER_RUNNING` or `UPDATE_IN_PROGRESS`; `1` with `UPDATE_VERSION_MISMATCH`, `DATABASE_MISSING`, `DATABASE_INTEGRITY_FAILED`, `DATABASE_STATE_MISMATCH` or `UPDATE_DATABASE_INCOMPATIBLE`, in which case use `yosuga restore`.

```powershell
yosuga update recover
```

```text
{"version":"1.0.0","failure":"UPDATE_START_TIMEOUT","instance_id":"0fea7a18-595d-40cd-971a-b62ca2873972","collections":1,"records":2}
```

#### Recovery

| Situation | What you see | What to do |
| --- | --- | --- |
| Regular backup | — | `yosuga server stop`, `yosuga backup <folder>`, `yosuga server start` |
| Undo recent changes, move to another PC, replace a damaged database | — | `yosuga server stop`, `yosuga restore <backup.db>` |
| Database lost or replaced by hand | `DATABASE_MISSING` or `DATABASE_STATE_MISMATCH` when starting | `yosuga restore <backup.db>`. Yosuga never creates an empty database in this case |
| Database damaged | `DATABASE_INTEGRITY_FAILED` when starting | `yosuga restore <backup.db>` |
| Update failed | Tray shows エラー; `server start` gives `UPDATE_RECOVERY_REQUIRED` | `yosuga update recover`. If it refuses because of the database, `yosuga restore <backup.db>` |
| Settings invalid | `CONFIG_INVALID` | Fix `server.port` in `config\settings.json` (the Tray offers to open it), then start |
| Port in use | `PORT_IN_USE` | Choose another `server.port`, then start |
| Server stopped restarting after three crashes | Tray shows エラー | Check `logs`, then start the server from the Tray or with `yosuga server start` |

Without a backup, Yosuga cannot recover a lost or damaged database.

## Safety Notes

- `yosuga restore` replaces your current data with the backup. The previous database is moved to `data\restore-*`, not deleted; keep that folder until you have checked the result.
- `yosuga mcp install` and `yosuga mcp uninstall` change the user settings of Claude Code and Codex. They only add or remove the entry named `yosuga` that points to this installation.
- Backups contain all your data unencrypted. Store them where only you can read them.
- Do not edit `config\install-state.json` or replace `data\yosuga.db` by hand; use `yosuga restore`.
