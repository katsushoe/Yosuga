# MCP Setup

[日本語](MCP_SETUP.ja.md)

This guide connects Claude Code and Codex to Yosuga so that they can read and write your collections, fields and records. The clients start `Yosuga.StdioProxy.exe` as a stdio MCP server; the proxy starts the Yosuga server if needed and forwards the tools to it on `127.0.0.1`.

## Values and Placeholders

Replace a placeholder together with its angle brackets. Do not type the brackets.

| Placeholder | Meaning | Default |
| --- | --- | --- |
| `<install folder>` | Folder Yosuga was installed into | `C:\Users\<user>\AppData\Local\Yosuga` (`%LOCALAPPDATA%\Yosuga`) |
| `<user>` | Your Windows user folder name | — |
| `<port>` | `server.port` in `<install folder>\config\settings.json` | `18765` |

Fixed values:

| Item | Value |
| --- | --- |
| Server name | `yosuga` |
| Transport | stdio |
| Command | `<install folder>\bin\Yosuga.StdioProxy.exe` |
| Arguments | `--install-root`, `<install folder>` |
| Authentication | None. Access is limited to your Windows user and to `127.0.0.1` |
| Environment variables | None |

## Prerequisites

- Yosuga is installed (see [README](README.md#installation)).
- Claude Code (`claude`) or Codex (`codex`) is installed and runs in a new PowerShell window.
- For the generated registration, `yosuga` is in your `PATH` (installer option "Add Yosuga to my user PATH"); otherwise use `<install folder>\bin\yosuga.cmd`.

## Authentication and Environment

Yosuga has no API key or token, and the registration contains no secrets. The Yosuga server listens only on `127.0.0.1`, and its control channel accepts only your Windows user. Any program you run as your user, including an MCP client, can use all tools, including deletion.

## Start the Server

You do not need to start anything by hand: when a client calls a tool, the proxy starts the server of `<install folder>` and waits up to 60 seconds for it. To check the server yourself:

```powershell
yosuga server status
```

Passing condition: exit code `0` and `"state":"Running"` in the output. While the server is Paused, tool calls other than `get_version` return `SERVER_PAUSED`; run `yosuga server resume`.

## Register Clients

Recommended: the generated registration. It registers the server in the user settings of the client, so it is available in every folder.

```powershell
yosuga mcp install claude
yosuga mcp install codex
```

or both at once: `yosuga mcp install all`.

| Item | Claude Code | Codex |
| --- | --- | --- |
| Run by | You, in a new PowerShell window | You, in a new PowerShell window |
| What it runs | `claude mcp add --transport stdio --scope user yosuga -- <command> --install-root <install folder>` | `codex mcp add yosuga -- <command> --install-root <install folder>` |
| Where it is written | `%USERPROFILE%\.claude.json` (or `%CLAUDE_CONFIG_DIR%\.claude.json`), `mcpServers.yosuga` | `%USERPROFILE%\.codex\config.toml` (or `%CODEX_HOME%\config.toml`), `[mcp_servers.yosuga]` |
| Scope | User | User (global) |
| Existing settings | Other servers are kept. An existing `yosuga` entry that points elsewhere is not changed (`conflict`) | Same |
| Passing condition | `{"client":"claude","status":"installed"}` and exit code `0` | `{"client":"codex","status":"installed"}` and exit code `0` |
| Afterwards | Start a new Claude Code session | Start a new Codex session |

The generated entries are the same as the manual settings below.

### Manual settings: Claude Code

Add the entry to `mcpServers` in `%USERPROFILE%\.claude.json` (keep the other keys of the file):

```json
{
  "mcpServers": {
    "yosuga": {
      "type": "stdio",
      "command": "C:\\Users\\<user>\\AppData\\Local\\Yosuga\\bin\\Yosuga.StdioProxy.exe",
      "args": ["--install-root", "C:\\Users\\<user>\\AppData\\Local\\Yosuga"],
      "env": {}
    }
  }
}
```

### Manual settings: Codex

Add to `%USERPROFILE%\.codex\config.toml`:

```toml
[mcp_servers.yosuga]
command = 'C:\Users\<user>\AppData\Local\Yosuga\bin\Yosuga.StdioProxy.exe'
args = ["--install-root", 'C:\Users\<user>\AppData\Local\Yosuga']
```

`command` is the proxy, and `--install-root` must be the installation folder exactly as written above; `yosuga mcp status` reports `conflict` for an entry with other values. The port is not part of the registration: the proxy reads `<port>` from `settings.json` each time, so changing the port needs no change here.

To remove the registration: `yosuga mcp uninstall all`.

## Multiple Workspaces

The registration is user-wide, so every project folder of Claude Code and Codex uses the same Yosuga data. Yosuga has no per-project data; organize data by collections. Only one Yosuga installation can run per Windows user.

## Verify the Connection

Check each step in order; continue only when it passes.

1. Server endpoint

   ```powershell
   Invoke-RestMethod http://127.0.0.1:18765/healthz
   ```

   Passing condition: `status` is `ok`. (Use your `<port>` if you changed it.)

2. Tool discovery: in a new client session, list MCP servers and tools (Claude Code: `/mcp`; Codex: `/mcp`). Passing condition: `yosuga` is connected and offers 24 tools: `get_version`, `list_collections`, `get_collection`, `create_collection`, `update_collection`, `delete_collection`, `reorder_collections`, `list_fields`, `create_field`, `update_field`, `delete_field`, `reorder_fields`, `create_option`, `update_option`, `delete_option`, `reorder_options`, `create_record`, `update_record`, `delete_record`, `list_records`, `search_records`, `create_records`, `update_records`, `delete_records`.

3. Client registration

   ```powershell
   yosuga mcp status
   ```

   Passing condition: `installed` for each client you registered.

4. Read-only tool call: ask the client "Call the yosuga get_version tool", then "List my Yosuga collections". Passing condition: a version is returned, then the collections you see in the management screen (an empty list on a new installation).

5. Overall check: create a collection with the client, then reload the management screen. Passing condition: the collection appears there.

## Troubleshooting

| Symptom | Cause | What to do |
| --- | --- | --- |
| `client_not_found` | `claude.exe` or `codex.exe` is not in `PATH` of this terminal | Open a new terminal where `claude --version` / `codex --version` works, or use the manual settings |
| `conflict` | A `yosuga` entry already exists and points to another program or folder | Remove that entry in the client (`claude mcp remove --scope user yosuga` / `codex mcp remove yosuga`) and run `yosuga mcp install` again |
| The client shows `yosuga` as failed | The server could not start | Run `yosuga server start` and read the error code; see [Recovery](COMMANDS.md#recovery) |
| Tool calls return `SERVER_PAUSED` | The server is Paused | `yosuga server resume` |
| Tool calls return `INSTALLATION_CONFLICT` | A Yosuga server from another installation folder runs for your user | Stop it, or register that installation instead |
| `yosuga` is not recognized | `bin` is not in `PATH` | Use `<install folder>\bin\yosuga.cmd`, or open a new terminal after installation |
