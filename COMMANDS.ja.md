# Commands

[English](COMMANDS.md)

`yosuga` コマンドについて説明します。このコマンドで、導入先のサーバーの制御、MCPクライアントへのYosugaの登録、データベースのバックアップと復元を行います。データそのものは、このコマンドではなく、管理画面、[Web API](src/Yosuga.Server/Api/api-v1.schema.json)、または[MCP](MCP_SETUP.ja.md)で編集します。

`yosuga` の実体は `<導入先>\bin\yosuga.cmd` です。インストーラーのオプション「Add Yosuga to my user PATH」を選んだ場合は、新しいターミナルでそのまま使えます。選ばなかった場合はフルパスで実行します。

## Command Groups

| グループ | コマンド | 説明 |
| --- | --- | --- |
| [サーバーの制御](#server-control) | `server status`、`server start`、`server stop`、`server restart`、`server pause`、`server resume` | サーバーの起動・停止・状態確認 |
| [MCPの登録](#mcp-registration) | `mcp install`、`mcp uninstall`、`mcp status` | Claude CodeとCodexへのYosugaの登録 |
| [バックアップと復旧](#backup-and-recovery) | `backup`、`restore`、`update recover` | データベースのコピーと復元、失敗した更新からの回復 |

## Common Options

| オプション | 説明 |
| --- | --- |
| `--root <パス>` | 操作する導入先フォルダー。コマンドの前に置きます（例：`yosuga --root "D:\Yosuga" server status`）。通常は省略します。`yosuga.cmd` が自身の導入先フォルダーを渡します |

終了コード（全コマンド共通）：

| コード | 意味 |
| --- | --- |
| `0` | 成功 |
| `1` | 失敗。`DATABASE_MISSING` などのエラーコードを標準エラー出力に出します |
| `2` | 不明なコマンド、または引数の誤り。使い方を表示します |
| `3` | サーバーが動いていません（`server status`、`server pause`、`server resume`、`server restart`） |
| `4` | サーバーの起動待ちがタイムアウトしました（`SERVER_START_TIMEOUT`、60秒） |
| `5` | `server start`：サーバーはすでに動いていました |
| `6` | 現在の状態では実行できません。例：`SERVER_RUNNING`、`UPDATE_IN_PROGRESS`、`UPDATE_RECOVERY_REQUIRED`、`UPDATE_NOT_FAILED`、`SERVER_STOPPING`、`INSTALLATION_CONFLICT`。コードを標準エラー出力に出します |

出力：結果は標準出力へ1行1つのJSONで出します。エラーは標準エラー出力へコード1つを出します。JSON内のパスの `\` は `\\` とエスケープされます。

Yosugaのサーバーは、Windowsユーザーごとに1つだけ動きます。同じユーザーの別の導入先フォルダーのサーバーが動いている場合、コマンドは `INSTALLATION_CONFLICT` を返します。

## Commands

### Server control

[`server status`](#yosuga-server-status) · [`server start`](#yosuga-server-start) · [`server stop`](#yosuga-server-stop) · [`server restart`](#yosuga-server-restart) · [`server pause`](#yosuga-server-pause) · [`server resume`](#yosuga-server-resume)

#### yosuga server status

サーバーの状態を表示します。

- 構文：`yosuga server status`
- 引数：なし。
- 処理：制御チャネルで稼働中のサーバーに問い合わせます。サーバーを起動はしません。
- 戻り値：`0` と状態のJSON。サーバーが動いていない場合は `3`（出力なし）。
- `data.state` は `Starting`、`Running`、`Paused`、`Stopping` のいずれかで、`data.pid` はサーバーのプロセスIDです。

```powershell
yosuga server status
```

```text
{"request_id":"71b5758c-023f-4646-bd45-0c410e499b10","success":true,"data":{"state":"Running","pid":38088},"error":null}
```

#### yosuga server start

サーバーを起動し、使える状態になるまで待ちます。

- 構文：`yosuga server start`
- 引数：なし。
- 処理：更新の状態を確認してからサーバーを起動し、応答するまで最大60秒待ちます。サーバーは要求を受け付ける前に、設定、データベースファイル、データベースの識別情報、`PRAGMA quick_check`、未適用のマイグレーションを確認します。
- 戻り値：起動した場合は `0`（出力なし）。すでに動いていた場合は `5`。タイムアウトは `4`。起動できなかった場合は `1` とコード（例：`CONFIG_INVALID`、`PORT_IN_USE`、`DATABASE_MISSING`、`DATABASE_STATE_MISMATCH`、`DATABASE_INTEGRITY_FAILED`、`DATABASE_MIGRATION_FAILED`）。更新の途中または未完了の更新の後は `6` と `UPDATE_IN_PROGRESS` または `UPDATE_RECOVERY_REQUIRED`。[復旧](#復旧)を参照してください。

```powershell
yosuga server start
```

```text
PORT_IN_USE
```

（失敗した場合だけ表示されます。この例は、ポートを別のプログラムが使っている場合です。）

#### yosuga server stop

サーバーを正常に停止します。

- 構文：`yosuga server stop`
- 引数：なし。
- 処理：サーバーに停止を依頼します。サーバーは処理中の要求を終えてから終了します。コマンドは依頼が受け付けられた時点で戻るため、停止の確認には `server status` を使います（終了コード `3` なら停止済み）。意図して停止したサーバーをTrayが再起動することはありません。
- 戻り値：`0` とサーバーの応答のJSON。サーバーが動いていなかった場合は `0`（出力なし）。

```powershell
yosuga server stop
```

```text
{"request_id":"c84d4dd0-372f-4670-9364-82efd08b21fb","success":true,"data":{"state":"Stopping","pid":27304},"error":null}
```

#### yosuga server restart

サーバーを停止し、終了を待ってから再び起動します。`config\settings.json` を変更した後に使います。

- 構文：`yosuga server restart`
- 引数：なし。
- 戻り値：再起動した場合は `0`。サーバーが動いていなかった場合は `3`（`server start` を使います）。それ以外は `server start` と同じです。

```powershell
yosuga server restart
```

#### yosuga server pause

MCPからのアクセスを一時停止します。管理画面とWeb APIは使えます。再開するまで、`get_version` 以外のMCPツール呼び出しは `SERVER_PAUSED` を返します。

- 構文：`yosuga server pause`
- 引数：なし。
- 戻り値：`0` とサーバーの応答のJSON（`data.state` は `Paused`）。サーバーが動いていない場合は `3`。

```powershell
yosuga server pause
```

#### yosuga server resume

一時停止を終えます。

- 構文：`yosuga server resume`
- 引数：なし。
- 戻り値：`0` とサーバーの応答のJSON（`data.state` は `Running`）。サーバーが動いていない場合は `3`。

```powershell
yosuga server resume
```

### MCP registration

[`mcp install`](#yosuga-mcp-install) · [`mcp uninstall`](#yosuga-mcp-uninstall) · [`mcp status`](#yosuga-mcp-status)

これらのコマンドは `PATH` にある `claude` と `codex` コマンドを呼び出し、各クライアントのユーザー設定に `yosuga` という名前のサーバーを登録します。結果はクライアントごとに1行ずつ `{"client":"<クライアント>","status":"<状態>"}` の形で出します。

| 状態 | 意味 |
| --- | --- |
| `installed` | この導入先フォルダーのYosugaが登録されています |
| `not_installed` | `yosuga` のエントリーは登録されていません |
| `conflict` | `yosuga` のエントリーはありますが、別のものを指しています。変更しません |
| `client_not_found` | `PATH` に `claude.exe` または `codex.exe` が見つかりません |
| `failed` | クライアントのコマンドが失敗したか、設定を読めませんでした |

登録されるエントリーの詳細は[MCPの設定](MCP_SETUP.ja.md)を参照してください。

#### yosuga mcp install

クライアントにYosugaを登録します。

- 構文：`yosuga mcp install <claude|codex|all>`
- 引数：`claude`（Claude Code、ユーザースコープ）、`codex`（Codex）、または `all`（両方）。
- 処理：コマンドが `<導入先>\bin\Yosuga.StdioProxy.exe`、引数が `--install-root <導入先>` のstdioサーバー `yosuga` を登録し、クライアントの設定を読み直して確認します。すでにこの導入先を指しているエントリーはそのままにします。
- 戻り値：指定したすべてのクライアントが `installed` なら `0`。いずれかが `conflict`、`client_not_found`、`failed` なら `1`。

```powershell
yosuga mcp install all
```

```text
{"client":"claude","status":"installed"}
{"client":"codex","status":"installed"}
```

#### yosuga mcp uninstall

登録を削除します。

- 構文：`yosuga mcp uninstall <claude|codex|all>`
- 引数：`mcp install` と同じです。
- 処理：`yosuga` エントリーがこの導入先を指している場合だけ削除します。別のプログラムの `yosuga` エントリーは `conflict` と報告し、残します。
- 戻り値：指定したすべてのクライアントが `not_installed` なら `0`。それ以外は `1`。

```powershell
yosuga mcp uninstall all
```

```text
{"client":"claude","status":"not_installed"}
{"client":"codex","status":"not_installed"}
```

#### yosuga mcp status

Yosugaが登録されているかを、何も変更せずに表示します。

- 構文：`yosuga mcp status`
- 引数：なし（両方のクライアントを確認します）。
- 戻り値：`0`。いずれかのクライアントが `conflict` または `failed` なら `1`。`client_not_found` では失敗になりません。

```powershell
yosuga mcp status
```

```text
{"client":"claude","status":"not_installed"}
{"client":"codex","status":"not_installed"}
```

### Backup and recovery

[`backup`](#yosuga-backup) · [`restore`](#yosuga-restore) · [`update recover`](#yosuga-update-recover) · [復旧](#復旧)

3つのコマンドはどれも、サーバーが停止している必要があります。先に `yosuga server stop` を実行してください。実行中は、Trayや他のコマンドがサーバーを起動したり、更新の状態を変えたりできません。

#### yosuga backup

データベースのコピーをフォルダーに書き出します。

- 構文：`yosuga backup <フォルダー>`
- 引数：`<フォルダー>` — 書き出し先のフォルダー。絶対パス、または現在のフォルダーからの相対パスです。なければ作成します。空白を含むパスは引用符で囲みます。
- 処理：SQLiteのバックアップ機能でデータベースを1つのファイル `yosuga-<UTC日時>.db`（例：`yosuga-20261208T052255Z.db`）へコピーし、コピーを確認（`PRAGMA quick_check`、データベースの識別情報、スキーマ）して、Collection数とRecord数を数えます。コピーはそれ単体で完結しており、`-wal`／`-shm` ファイルをコピーする必要はありません。
- 戻り値：`0` とJSON（`path`、`instance_id`、`collections`、`records`）。サーバーが動いている場合は `6` と `SERVER_RUNNING`。`1` と `DATABASE_MISSING`、`DATABASE_INTEGRITY_FAILED`、または `BACKUP_ALREADY_EXISTS`（同名のファイルがあります。1秒待って再実行してください）。

```powershell
yosuga server stop
yosuga backup "$env:USERPROFILE\Documents\Yosuga backups"
yosuga server start
```

```text
{"path":"C:\\Users\\you\\Documents\\Yosuga backups\\yosuga-20261208T052255Z.db","instance_id":"0fea7a18-595d-40cd-971a-b62ca2873972","collections":1,"records":2,"set_aside":null,"same_lineage":null}
```

#### yosuga restore

データベースをバックアップで置き換え、サーバーを起動します。

- 構文：`yosuga restore <ファイル.db>`
- 引数：`<ファイル.db>` — `yosuga backup` が書き出したファイル（またはサーバーの停止中にコピーした `data\yosuga.db`）。
- 処理：
  1. バックアップを一時ファイルにコピーして確認します。Yosugaのデータベースであること（`RESTORE_SOURCE_INVALID`）、導入されている版より新しくないこと（`RESTORE_SCHEMA_NEWER`）を確認し、確認に失敗した場合は何も変更しません。バックアップファイル自体は変更しません。
  2. 現在の `data\yosuga.db`（`-wal`／`-shm` を含む）と `config\install-state.json` のコピーを `data\restore-<UTC日時>-<ID>` へ退避します。
  3. 確認済みのコピーを配置します。バックアップが別の導入（別のPCや再導入）のものである場合は、サーバーが受け付けるように、バックアップのデータベースの識別情報を記録します（`same_lineage` は `false`）。
  4. サーバーを起動します。古い版のバックアップは、サーバーの起動時に更新されます。
- 戻り値：`0` とJSON（`path`、`instance_id`、`collections`、`records`、`set_aside`、`same_lineage`）の後にサーバーの起動。`6` と `SERVER_RUNNING` または `UPDATE_IN_PROGRESS`。`1` と `RESTORE_SOURCE_MISSING`、`RESTORE_SOURCE_INVALID`、または `RESTORE_SCHEMA_NEWER`。データベースの置き換え後に起動が失敗した場合も、JSONは出力済みなので、以前のデータベースの場所がわかります。
- 更新の失敗後にも実行できます。その場合、更新の状態は通常に戻ります。
- 復元が中断された場合は、同じコマンドをもう一度実行します。最初の退避フォルダーに以前のデータベースが残っています。

```powershell
yosuga server stop
yosuga restore "$env:USERPROFILE\Documents\Yosuga backups\yosuga-20261208T052255Z.db"
```

```text
{"path":"C:\\Users\\you\\Documents\\Yosuga backups\\yosuga-20261208T052255Z.db","instance_id":"0fea7a18-595d-40cd-971a-b62ca2873972","collections":1,"records":2,"set_aside":"C:\\Users\\you\\AppData\\Local\\Yosuga\\data\\restore-20261208T052307Z-b81c2cfc386f40658362b0ab787d54c2","same_lineage":true}
```

退避フォルダーは自動では削除されません。不要になった古いものはご自身で削除してください。

#### yosuga update recover

失敗して前の版へ戻せなかった更新のエラー状態から、現在のデータベースを保ったまま抜け出し、サーバーを起動します。

- 構文：`yosuga update recover`
- 引数：なし。
- 処理：更新の状態が失敗であり、実行中のプログラムが現在の版として記録された版であることが必要です。現在のデータベースを確認（存在、`PRAGMA quick_check`、識別情報、この版が知っているスキーマ）し、確認に通れば更新の状態を通常に戻し、記録された失敗内容と件数を出力して、サーバーを起動します。データベースは変更しません。
- 戻り値：`0` とJSON（`version`、`failure`、`instance_id`、`collections`、`records`）。`6` と `UPDATE_NOT_FAILED`（失敗した更新がない）、`SERVER_RUNNING`、または `UPDATE_IN_PROGRESS`。`1` と `UPDATE_VERSION_MISMATCH`、`DATABASE_MISSING`、`DATABASE_INTEGRITY_FAILED`、`DATABASE_STATE_MISMATCH`、または `UPDATE_DATABASE_INCOMPATIBLE`。この場合は `yosuga restore` を使います。

```powershell
yosuga update recover
```

```text
{"version":"1.0.0","failure":"UPDATE_START_TIMEOUT","instance_id":"0fea7a18-595d-40cd-971a-b62ca2873972","collections":1,"records":2}
```

#### 復旧

| 状況 | 表示 | 対処 |
| --- | --- | --- |
| 定期的なバックアップ | — | `yosuga server stop`、`yosuga backup <フォルダー>`、`yosuga server start` |
| 最近の変更を取り消す、別のPCへ移す、壊れたデータベースを置き換える | — | `yosuga server stop`、`yosuga restore <バックアップ.db>` |
| データベースがなくなった、または手で置き換えた | 起動時に `DATABASE_MISSING` または `DATABASE_STATE_MISMATCH` | `yosuga restore <バックアップ.db>`。この場合、Yosugaが空のデータベースを作ることはありません |
| データベースが壊れた | 起動時に `DATABASE_INTEGRITY_FAILED` | `yosuga restore <バックアップ.db>` |
| 更新が失敗した | Trayに「エラー」、`server start` で `UPDATE_RECOVERY_REQUIRED` | `yosuga update recover`。データベースを理由に拒否された場合は `yosuga restore <バックアップ.db>` |
| 設定が不正 | `CONFIG_INVALID` | `config\settings.json` の `server.port` を直して（Trayから開けます）、起動します |
| ポートが使用中 | `PORT_IN_USE` | 別の `server.port` を選んで、起動します |
| 3回の異常終了でサーバーの再起動が止まった | Trayに「エラー」 | `logs` を確認してから、Trayまたは `yosuga server start` でサーバーを起動します |

バックアップがない場合、なくなったデータベースや壊れたデータベースをYosugaで復旧することはできません。

## Safety Notes

- `yosuga restore` は現在のデータをバックアップで置き換えます。以前のデータベースは削除せず `data\restore-*` へ移します。結果を確認するまで、そのフォルダーを残してください。
- `yosuga mcp install` と `yosuga mcp uninstall` は、Claude CodeとCodexのユーザー設定を変更します。追加・削除するのは、この導入先を指す `yosuga` という名前のエントリーだけです。
- バックアップには、すべてのデータが暗号化されずに含まれます。ご本人だけが読める場所に保管してください。
- `config\install-state.json` を編集したり、`data\yosuga.db` を手で置き換えたりしないでください。`yosuga restore` を使います。
