# Yosuga

[English](README.md)

Yosugaは、構造化されたデータを管理するWindowsアプリです。開発用ソリューションには、ASP.NET CoreのヘルスチェックとReactの起動画面があります。

.NET 10 SDKとNode.js 22.12以降の22系、または24以降を用意し、リポジトリのルートでPowerShellから実行します。

```powershell
dotnet restore Yosuga.sln --locked-mode
dotnet test Yosuga.sln -c Release --no-restore
npm.cmd --prefix web/Yosuga.WebUI ci
npm.cmd --prefix web/Yosuga.WebUI run build
```

テストはサーバーの `GET /healthz` を確認します。フロントエンドのビルド結果は `web/Yosuga.WebUI/dist` に出力します。

Windowsのインストール構成でサーバーは設定したポートの `127.0.0.1` に待ち受けます。Web APIは `/api/v1`、MCP Streamable HTTPは `/mcp` です。Web APIとMCPは同じSQLiteデータを使います。[操作とJSON Schema](src/Yosuga.Server/Api/api-v1.schema.json)

Windowsでは、CLIでサーバーの起動・停止・再起動・一時停止・再開・状態確認を行えます。MCPの登録・解除はインストール先の `bin/Yosuga.StdioProxy.exe` を使い、CodexとClaude Codeのユーザー設定に反映します。別のコマンドが同じ `yosuga` 名で登録されている場合は競合を報告します。
