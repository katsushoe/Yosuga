# Configuration

[English](CONFIG.md)

Yosugaが導入先フォルダーで読み書きするファイルと、変更できる設定1つについて説明します。

## Configuration Directory

すべてのファイルは導入先フォルダー（既定 `%LOCALAPPDATA%\Yosuga`、以下 `<導入先>`）の下にあります。

| パス | 内容 |
| --- | --- |
| `config\settings.json` | 利用者の設定（このページ） |
| `config\install-state.json` | 内部状態：導入ID、データベースの識別情報、使用中の版、更新の段階。編集しないでください。代わりに `yosuga restore` と `yosuga update recover` を使います |
| `config\release-public-key.pem` | 更新パッケージの検証に使う公開鍵 |
| `config\update.lock` | 更新・復元・回復の実行中に使うロックファイル |
| `data\yosuga.db` | データ（SQLite）。サーバーの稼働中は隣に `yosuga.db-wal` と `yosuga.db-shm` ができることがあります |
| `data\restore-*` | `yosuga restore` が退避したデータベースと状態ファイル |
| `logs` | Trayとサーバーのログ（`tray-<日付>.log`、`server-<日付>.log`。日時はUTC）。エラーと、開始・終了とその理由を記録します。開始に対応する終了がない場合は、外部から強制終了されたことを示します。30日より古い `*.log` はTrayの起動時に削除します |
| `app\<version>` | 導入されている版（現在の版と1つ前の版）のプログラムファイル |
| `bin` | `yosuga.cmd` と `Yosuga.StdioProxy.exe`（コマンドとMCPの起動プログラム） |

アンインストーラーは `config`、`data`、`logs` を残します。

## File Generation

| ファイル | 作成者 |
| --- | --- |
| `config\settings.json` | ファイルがない状態でサーバーが起動したとき、サーバーが既定のポートで作成します。作成後は編集できます |
| `config\install-state.json` | 初回起動時にサーバーが作成し、更新と復元で更新します。プログラムが作成するファイルで、編集用ではありません |
| `config\release-public-key.pem` | インストーラー |
| `data\yosuga.db` | データベースと状態ファイルがどちらもない初回起動時に、サーバーが作成します。失われたデータベースの代わりに空のデータベースを作ることはありません |
| `logs\*` | Trayとサーバー |

## Main Settings

`settings.json` はJSONのオブジェクトです。未知のキーは無視します。

| キー | 型 | 必須 | 既定値 | 説明 |
| --- | --- | --- | --- | --- |
| [`server`](#server) | object | はい | — | サーバーの設定 |
| [`server.port`](#serverport) | integer | はい | `18765` | 管理画面、Web API、MCPが使う `127.0.0.1` のTCPポート |

### server

サーバーの設定をまとめます。子要素：[`server.port`](#serverport)。

- 必須：ファイルがある場合ははい。`server` がないファイルは `CONFIG_INVALID` です。
- 型：object。

### server.port

サーバーが待ち受けるTCPポートです（`127.0.0.1` のみ）。管理画面は `http://127.0.0.1:<port>/`、Web APIは `http://127.0.0.1:<port>/api/v1`、MCPは `http://127.0.0.1:<port>/mcp` です。

- 必須：ファイルがある場合ははい。
- 型：integer。
- 既定値：`18765`。`settings.json` がない場合にサーバーが書き込みます。
- 省略時・不正時（ない、整数でない、1～65535の範囲外、ファイルが正しいJSONでない）：サーバーは起動せず `CONFIG_INVALID` を報告します。Trayは原因を説明し、ファイルを開くか尋ねます。
- ポートを別のプログラムが使用中、またはWindowsが予約している場合：サーバーは起動せず `PORT_IN_USE` を報告します。別のポートを選んでください。
- 範囲：1～65535。ほかのプログラムが使わない1024より大きいポートを推奨します。
- 反映：次のサーバー起動時。変更後に `yosuga server restart`（またはTrayで停止してから起動）を実行します。
- 関連：MCPの起動プログラムはクライアントが接続するたびにこのファイルからポートを読むため、MCPの登録を変える必要はありません。
- セキュリティ：サーバーは `127.0.0.1` だけで待ち受けます。ポートを変えてもネットワークには公開されません。

設定例：

```json
{
  "server": {
    "port": 18765
  }
}
```

## Profile Settings

Yosugaにプロファイルはありません。1つの導入先は1人のWindowsユーザーが使い、Windowsユーザーごとに同時に動くYosugaサーバーは1つだけです。

## Samples

ポート18800を使う場合：

```json
{
  "server": {
    "port": 18800
  }
}
```

保存後：

```powershell
yosuga server restart
yosuga server status
```

新しいポートでサーバーが動いていれば、2つ目のコマンドは `"state":"Running"` を表示します。
