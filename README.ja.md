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
