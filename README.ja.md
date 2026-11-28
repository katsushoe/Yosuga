# Yosuga

[English](README.md)

Yosugaは、構造化されたデータを管理するWindowsアプリです。

.NET 10 SDKとNode.js 22.12以降の22系、または24以降を用意し、リポジトリのルートでPowerShellから実行します。サーバーのビルドがWeb UIのビルド結果を取り込むため、先にWeb UIをビルドします。

```powershell
npm.cmd --prefix web/Yosuga.WebUI ci
npm.cmd --prefix web/Yosuga.WebUI run build
dotnet restore Yosuga.sln --locked-mode
dotnet test Yosuga.sln -c Release --no-restore
```

Web UIのビルド結果は `web/Yosuga.WebUI/dist` に出力され、サーバーの出力先の `webui` フォルダーへコピーされます。インストール構成のサーバーは、このWeb UIを `http://127.0.0.1:<port>/` で配信します。画面では、Collectionの追加・編集・削除・並び替え、Fieldと選択肢の管理、セルの直接編集、キーワード検索とフィルター、並び替え、ページ移動、列の表示・順序・幅の保存ができます。

Web UIだけを開発するときは、起動中のサーバーを `YOSUGA_SERVER`（既定は `http://127.0.0.1:18765`）で指定し、`npm.cmd --prefix web/Yosuga.WebUI run dev` を実行します。

Windowsのインストール構成でサーバーは設定したポートの `127.0.0.1` に待ち受けます。Web APIは `/api/v1`、MCP Streamable HTTPは `/mcp` です。Web APIとMCPは同じSQLiteデータを使います。[操作とJSON Schema](src/Yosuga.Server/Api/api-v1.schema.json)

Windowsでは、CLIでサーバーの起動・停止・再起動・一時停止・再開・状態確認を行えます。MCPの登録・解除はインストール先の `bin/Yosuga.StdioProxy.exe` を使い、CodexとClaude Codeのユーザー設定に反映します。別のコマンドが同じ `yosuga` 名で登録されている場合は競合を報告します。
