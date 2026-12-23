# Yosuga

[English](README.md)

Yosugaは、構造化されたデータ（型付きのFieldを持つRecordを集めたCollection）を管理するWindowsアプリです。ブラウザーで開く管理画面でデータを編集し、Claude CodeやCodexなどのAIクライアントはMCPで同じデータを読み書きします。すべてお使いのPC上で、Windowsユーザー本人だけのために動きます。サーバーは `127.0.0.1` だけで待ち受け、データは1つのSQLiteファイルに保存します。

## Getting Started

1. `Yosuga-<version>-win-x64.msi` を実行し、「Start Yosuga when I sign in」と「Add Yosuga to my user PATH」の2つのオプションを選んだままにします。
2. セットアップが終わると、タスクバーの通知領域にYosugaのアイコンが表示され、サーバーが起動します。アイコンの点が緑なら稼働中です。
3. アイコンを右クリックして **管理画面を開く** を選ぶか、アイコンをダブルクリックします。`http://127.0.0.1:18765/` で管理画面が開きます。
4. Collectionを追加し、Fieldを追加してから、表の中で直接Recordを追加・編集します。
5. Claude CodeやCodexからデータを使うには、新しいPowerShellウィンドウで `yosuga mcp install all` を実行します。[MCPの設定](MCP_SETUP.ja.md)を参照してください。

## Installation

### Installer

必要環境：Windows 10または11（x64）。管理者権限は不要で、現在のWindowsユーザー用に導入します。

| 項目 | 内容 |
| --- | --- |
| 既定の導入先 | `%LOCALAPPDATA%\Yosuga`（セットアップで別のフォルダーを選べます） |
| スタートメニュー | `Yosuga` |
| オプション「Start Yosuga when I sign in」 | Windowsへのサインイン時にYosugaを起動するタスク `Yosuga-<ご自身のSID>` を、タスク スケジューラに登録します。後からやめるときは、タスク スケジューラでこのタスクを無効にします |
| オプション「Add Yosuga to my user PATH」 | ユーザーの `PATH` に `<導入先>\bin` を追加し、新しいターミナルで `yosuga` を使えるようにします |

新しい版へは、Trayの更新メニュー（[更新](#更新)を参照）か、新しい版のMSIの実行で移行します。MSIはYosugaを停止し、同じフォルダーのプログラムファイルを入れ替え、2つのオプションの選択を引き継ぎます。新しい版の上に古い版のMSIは導入できません。

画面を出さずに導入する場合は `msiexec /i Yosuga-<version>-win-x64.msi /qn` を実行します。指定できるプロパティ：`INSTALLFOLDER=<フォルダー>`（初回の導入のみ）、オプションを外す `YOSUGA_STARTUP=0`・`YOSUGA_PATH=0`。

削除はWindowsの **設定 > アプリ > インストールされているアプリ > Yosuga > アンインストール** から行います。アンインストーラーは先にYosugaを停止し、プログラムファイル（Trayの更新で追加した版を含む）、ショートカット、サインイン時の起動の登録、追加した `PATH` を削除します。`data`（データベース）、`config`、`logs` は残すため、同じフォルダーへ再導入すると同じデータで続けられます。データを完全に消したい場合だけ、これらのフォルダーをご自身で削除してください。

### Binary Archive

リリースのZIPファイル（`Yosuga-<version>-win-x64.zip`）は、Trayの更新機能が使う更新パッケージです。単独では導入できないため、MSIで導入してください。

### Source Build

必要環境：.NET 10 SDKと、Node.js 22.12以降の22系、または24以降。リポジトリのルートでPowerShellから実行します。サーバーのビルドがWeb UIのビルド結果を取り込むため、先にWeb UIをビルドします。

```powershell
npm.cmd --prefix web/Yosuga.WebUI ci
npm.cmd --prefix web/Yosuga.WebUI run build
dotnet restore Yosuga.sln --locked-mode
dotnet test Yosuga.sln -c Release --no-restore
```

Web UIは `web/Yosuga.WebUI/dist` に出力され、サーバーの出力先の `webui` フォルダーへコピーされます。Web UIだけを開発するときは、起動中のサーバーを `YOSUGA_SERVER`（既定は `http://127.0.0.1:18765`）で指定し、`npm.cmd --prefix web/Yosuga.WebUI run dev` を実行します。

## Configuration

設定はサーバーのポート1つだけで、`<導入先>\config\settings.json` の `server.port`（既定 `18765`）です。Trayメニューの **設定** でファイルを開けます。[設定](CONFIG.ja.md)を参照してください。

## Usage

### Trayメニュー

| メニュー項目 | 動作 |
| --- | --- |
| 管理画面を開く | 既定のブラウザーで管理画面を開きます |
| ログフォルダーを開く | `<導入先>\logs` を開きます |
| 設定 | `config\settings.json` を開きます |
| 更新を確認／更新をダウンロード／更新を適用 | [更新](#更新)を参照 |
| バージョン情報 | 導入されている版を表示します |
| サーバー | 状態を表示し、状態を確認・起動・停止・一時停止・再開を選べます |
| 終了 | Trayを閉じます。サーバーは停止するまで動き続けます |

アイコンの点と「状態」の行がサーバーの状態を示します：緑は稼働中、黄は一時停止中・起動中・別のフォルダーのYosugaが起動中、赤はエラー、灰色は停止中です。一時停止中は管理画面とWeb APIは使えますが、MCPのツール呼び出しは `SERVER_PAUSED` で拒否されます。サーバーが予期せず終了するとTrayが再起動します。5分以内に3回異常終了すると再起動をやめ、エラーを表示します。

### コマンドライン

`yosuga` コマンドで、サーバーの制御、MCPの登録、バックアップと復元を行います。[コマンド](COMMANDS.ja.md)を参照してください。

```powershell
yosuga server status
```

### バックアップと復元

Yosugaには自動バックアップがありません。定期的にバックアップしてください。

```powershell
yosuga server stop
yosuga backup "$env:USERPROFILE\Documents\Yosuga backups"
yosuga server start
```

バックアップの時点に戻すときや、データを別のPCへ移すときは、サーバーを停止して `yosuga restore <バックアップファイル>` を実行します。それまでのデータベースは `<導入先>\data\restore-*` に残ります。[コマンド](COMMANDS.ja.md#yosuga-restore)と[復旧](COMMANDS.ja.md#復旧)を参照してください。

### 更新

TrayはGitHub Releasesに新しい版があるかを起動時に1回確認します。**更新を確認** で改めて確認し、**更新をダウンロード** でパッケージをダウンロードして検証（SHA-256と発行者の署名）し、**更新を適用** で導入します。適用するとサーバーを停止し、新しい版へ切り替えて、元の状態（稼働中・一時停止中・停止中）で起動し直します。新しい版が起動できず、データベースが前の版でも読める場合は、自動で前の版へ戻します。更新が失敗して前の版へ戻せなかった場合は、`yosuga update recover` を実行します。

## Documentation

- [設定](CONFIG.ja.md)
- [コマンド](COMMANDS.ja.md)
- [MCPの設定](MCP_SETUP.ja.md)
- [Web APIの操作とJSON Schema](src/Yosuga.Server/Api/api-v1.schema.json)

## Security

- サーバーは `127.0.0.1` への、`Host` が一致する接続だけを受け付け、他のオリジンからのブラウザーの要求を拒否します。
- Trayと `yosuga` コマンドが使う制御チャネルは、ご本人のWindowsユーザー（どのサインインセッションからでも）だけを受け付け、ネットワーク経由の接続を拒否します。
- ログイン機能やデータベースファイルの暗号化はありません。ご本人のWindowsユーザーでサインインできる人はデータを読めます。バックアップはご本人だけがアクセスできるフォルダーに保管してください。

## License

Yosugaは[MITライセンス](LICENSE)で公開しています。
