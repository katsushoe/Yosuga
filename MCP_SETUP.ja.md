# MCP Setup

[English](MCP_SETUP.md)

Claude CodeとCodexをYosugaにつなぎ、Collection、Field、Recordを読み書きできるようにする手順です。クライアントは `Yosuga.StdioProxy.exe` をstdioのMCPサーバーとして起動します。このプロキシーが必要に応じてYosugaのサーバーを起動し、`127.0.0.1` 上のサーバーへツールを中継します。

## Values and Placeholders

プレースホルダーは山かっこごと置き換えます。山かっこは入力しません。

| プレースホルダー | 意味 | 既定値 |
| --- | --- | --- |
| `<導入先>` | Yosugaを導入したフォルダー | `C:\Users\<ユーザー>\AppData\Local\Yosuga`（`%LOCALAPPDATA%\Yosuga`） |
| `<ユーザー>` | Windowsのユーザーフォルダー名 | — |
| `<ポート>` | `<導入先>\config\settings.json` の `server.port` | `18765` |

固定の値：

| 項目 | 値 |
| --- | --- |
| サーバー名 | `yosuga` |
| トランスポート | stdio |
| コマンド | `<導入先>\bin\Yosuga.StdioProxy.exe` |
| 引数 | `--install-root`、`<導入先>` |
| 認証 | なし。アクセスはご本人のWindowsユーザーと `127.0.0.1` に限られます |
| 環境変数 | なし |

## Prerequisites

- Yosugaが導入されていること（[README](README.ja.md#installation)を参照）。
- Claude Code（`claude`）またはCodex（`codex`）が導入され、新しいPowerShellウィンドウで実行できること。
- 自動登録を使う場合は、`yosuga` が `PATH` にあること（インストーラーのオプション「Add Yosuga to my user PATH」）。ない場合は `<導入先>\bin\yosuga.cmd` を使います。

## Authentication and Environment

YosugaにはAPIキーやトークンがなく、登録内容に秘密情報は含まれません。Yosugaのサーバーは `127.0.0.1` だけで待ち受け、制御チャネルはご本人のWindowsユーザーだけを受け付けます。MCPクライアントを含め、ご本人のユーザーで動くプログラムは、削除を含むすべてのツールを使えます。

## Start the Server

手でサーバーを起動する必要はありません。クライアントがツールを呼び出すと、プロキシーが `<導入先>` のサーバーを起動し、最大60秒待ちます。サーバーを自分で確認するには次を実行します。

```powershell
yosuga server status
```

合格条件：終了コードが `0` で、出力に `"state":"Running"` があること。サーバーが一時停止中（Paused）の間は、`get_version` 以外のツール呼び出しが `SERVER_PAUSED` を返します。`yosuga server resume` を実行してください。

## Register Clients

推奨は自動登録です。クライアントのユーザー設定にサーバーを登録するため、どのフォルダーからでも使えます。

```powershell
yosuga mcp install claude
yosuga mcp install codex
```

両方を一度に登録する場合は `yosuga mcp install all` です。

| 項目 | Claude Code | Codex |
| --- | --- | --- |
| 実行者 | ご本人が新しいPowerShellウィンドウで | ご本人が新しいPowerShellウィンドウで |
| 内部で実行するもの | `claude mcp add --transport stdio --scope user yosuga -- <コマンド> --install-root <導入先>` | `codex mcp add yosuga -- <コマンド> --install-root <導入先>` |
| 書き込み先 | `%USERPROFILE%\.claude.json`（または `%CLAUDE_CONFIG_DIR%\.claude.json`）の `mcpServers.yosuga` | `%USERPROFILE%\.codex\config.toml`（または `%CODEX_HOME%\config.toml`）の `[mcp_servers.yosuga]` |
| スコープ | ユーザー | ユーザー（グローバル） |
| 既存の設定 | 他のサーバーはそのまま残ります。別のものを指す既存の `yosuga` エントリーは変更しません（`conflict`） | 同じ |
| 合格条件 | `{"client":"claude","status":"installed"}` と終了コード `0` | `{"client":"codex","status":"installed"}` と終了コード `0` |
| その後 | Claude Codeの新しいセッションを開始します | Codexの新しいセッションを開始します |

自動登録されるエントリーは、次の手動設定と同じ内容です。

### Manual settings: Claude Code

`%USERPROFILE%\.claude.json` の `mcpServers` にエントリーを追加します（ファイルの他のキーは残します）。

```json
{
  "mcpServers": {
    "yosuga": {
      "type": "stdio",
      "command": "C:\\Users\\<ユーザー>\\AppData\\Local\\Yosuga\\bin\\Yosuga.StdioProxy.exe",
      "args": ["--install-root", "C:\\Users\\<ユーザー>\\AppData\\Local\\Yosuga"],
      "env": {}
    }
  }
}
```

### Manual settings: Codex

`%USERPROFILE%\.codex\config.toml` に追加します。

```toml
[mcp_servers.yosuga]
command = 'C:\Users\<ユーザー>\AppData\Local\Yosuga\bin\Yosuga.StdioProxy.exe'
args = ["--install-root", 'C:\Users\<ユーザー>\AppData\Local\Yosuga']
```

`command` はプロキシーで、`--install-root` は上記のとおり導入先フォルダーと完全に一致させます。値が異なるエントリーは、`yosuga mcp status` が `conflict` と報告します。ポートは登録内容に含まれません。プロキシーが毎回 `settings.json` から `<ポート>` を読むため、ポートを変えてもここを変更する必要はありません。

登録を削除するには `yosuga mcp uninstall all` を実行します。

## Multiple Workspaces

登録はユーザー全体に対して行うため、Claude CodeとCodexのどのプロジェクトフォルダーからも同じYosugaのデータを使います。Yosugaにはプロジェクトごとのデータはないため、データはCollectionで整理します。Windowsユーザーごとに動かせるYosugaの導入は1つだけです。

## Verify the Connection

各手順を順に確認し、合格した場合だけ次へ進みます。

1. サーバーのエンドポイント

   ```powershell
   Invoke-RestMethod http://127.0.0.1:18765/healthz
   ```

   合格条件：`status` が `ok` であること。（ポートを変えた場合は `<ポート>` を使います。）

2. ツールの検出：クライアントの新しいセッションでMCPサーバーとツールを一覧表示します（Claude Code：`/mcp`、Codex：`/mcp`）。合格条件：`yosuga` が接続済みで、次の24個のツールがあること：`get_version`、`list_collections`、`get_collection`、`create_collection`、`update_collection`、`delete_collection`、`reorder_collections`、`list_fields`、`create_field`、`update_field`、`delete_field`、`reorder_fields`、`create_option`、`update_option`、`delete_option`、`reorder_options`、`create_record`、`update_record`、`delete_record`、`list_records`、`search_records`、`create_records`、`update_records`、`delete_records`。

3. クライアントの登録

   ```powershell
   yosuga mcp status
   ```

   合格条件：登録した各クライアントが `installed` であること。

4. 読み取りだけのツール呼び出し：クライアントに「yosugaのget_versionツールを呼び出して」、続けて「Yosugaのコレクションを一覧表示して」と依頼します。合格条件：版が返り、続いて管理画面と同じCollectionが返ること（新しい導入では空の一覧）。

5. 全体の確認：クライアントでCollectionを作成し、管理画面を再読み込みします。合格条件：そのCollectionが表示されること。

## Troubleshooting

| 症状 | 原因 | 対処 |
| --- | --- | --- |
| `client_not_found` | このターミナルの `PATH` に `claude.exe` または `codex.exe` がない | `claude --version`／`codex --version` が動く新しいターミナルを開くか、手動設定を使います |
| `conflict` | 別のプログラムやフォルダーを指す `yosuga` エントリーがすでにある | クライアントでそのエントリーを削除し（`claude mcp remove --scope user yosuga`／`codex mcp remove yosuga`）、`yosuga mcp install` を再実行します |
| クライアントで `yosuga` が失敗と表示される | サーバーを起動できなかった | `yosuga server start` を実行してエラーコードを確認します。[復旧](COMMANDS.ja.md#復旧)を参照してください |
| ツール呼び出しが `SERVER_PAUSED` を返す | サーバーが一時停止中 | `yosuga server resume` |
| ツール呼び出しが `INSTALLATION_CONFLICT` を返す | 同じユーザーで、別の導入先フォルダーのYosugaのサーバーが動いている | それを停止するか、その導入先を登録します |
| `yosuga` が認識されない | `bin` が `PATH` にない | `<導入先>\bin\yosuga.cmd` を使うか、導入後に新しいターミナルを開きます |
