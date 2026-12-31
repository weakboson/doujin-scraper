# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## コマンド

- `npm run build` - TypeScriptを `dest/` にコンパイル
- `.\install.ps1` - 全体をビルドし、常駐アプリをタスクスケジューラに登録して起動 (`-Uninstall` で解除)
- `dotnet build tray` - 常駐アプリだけをビルド
- `bin/scrape-dmm.sh` / `bin/scrape-dlsite.sh` - 作品情報の一覧を `data/` に作る (Node.jsを直接使う)
- `bin/rename-dmm.sh` / `bin/rename-dlsite.sh` - 一覧をもとに改名する (Docker + Ruby)

## アーキテクチャ

### 取得処理 (`src/`)
- `scraper.ts` - Chromeの起動、1件分の取得、失敗の分類 (`notfound` / `network` / `error`)
- `doujin-scraper.ts` (FANZA)、`dlsite-scraper.ts` (DLsite) - ページから名前を読み取る
- `worker.ts` - 常駐アプリ用。標準入力のID 1行ごとに、結果のJSONを1行返す
- `cli.ts`、`index.ts` (FANZA)、`dlsite.ts` (DLsite) - bashスクリプト用
- puppeteer-coreでインストール済みのChromeを使う。画像やスクリプトは読み込まない

### 常駐アプリ (`tray/`, C# WinForms)
- `Engine.cs` - 監視、全件確認、順番待ち、改名。処理は1つのループで1件ずつ
- `ScraperProcess.cs` - `dest/worker.js` を起動する。Job Objectで優先度を下げ、Chromeごと終わらせる
- `FullscreenDetector.cs` - 全画面のアプリの検知
- `TrayContext.cs` - アイコンとメニュー
- `Storage.cs` - 設定、状態、ログ。いずれも `data/` に置く

### ファイル命名規則
- 形式: `[サークル/作者]タイトル.zip`。DLsiteは「作者」欄があれば作者、なければサークル名
- Windowsで使えない文字は似た文字に置き換える。対応表は `tray/FileNames.cs` と `bin/rename_dlfile.rb` で揃える
