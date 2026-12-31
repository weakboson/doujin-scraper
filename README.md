# doujin-scraper

DLsite / FANZA からダウンロードしたzipを、作品情報をもとに `[サークル/作者]タイトル.zip` へ改名する。

## Windows用の常駐アプリ

`Downloads\doujin` に `RJ数字.zip` か `d_数字.zip` が追加されると、自動で改名する。

必要なもの: .NET SDK 10、Node.js 22.12以降、Google Chrome

```powershell
.\install.ps1             # ビルド、ログオン時の起動を登録、起動
.\install.ps1 -Uninstall  # 登録を消して止める
```

| アイコン | 状態 |
| --- | --- |
| 緑 ✓ | 監視中 |
| 青 ↓ | 処理中 |
| 黄 ‖ | 一時停止(手動、または全画面のアプリが終わるのを待っている) |
| 赤 ! | エラー。作品ごとの失敗は「ログを開く」で消える |

- 全画面のアプリ(動画の全画面再生を含む)が手前にある間は、新しい処理を始めない。処理中の1件は最後まで行う。
- 失敗した分は記録して次へ進む。ページがない作品は自動では再試行せず、それ以外は6時間おきに合計3回まで試す。「今すぐ全件確認」はすべてやり直す。
- 同じ名前のファイルがあれば上書きせず、末尾に ` (RJ数字)` などを付ける。
- 初回起動時からあったファイルは処理しない。`app\DoujinTray.exe --try 10` で10件だけ、`includeExisting` を `true` にすると全部が対象になる。

`data` フォルダの中身:

| ファイル | 内容 |
| --- | --- |
| `settings.json` | 設定(フォルダ、確認の間隔など)。変更後はアプリを起動し直す |
| `app.log` | ログ |
| `rename-history.tsv` | 改名前後の名前 |
| `state.json` | 失敗の記録と、対象外にした既存ファイル。消すと、その時点であるファイルが対象外になる |

## スクリプトで使う

対象フォルダは環境変数 `BASEDIR` で変えられる(既定は `~/Downloads/doujin`)。

```shell
# ダウンロード済みファイルからサークルと名前のリストを作成
bin/scrape-dmm.sh
# リストを元にリネーム
bin/rename-dmm.sh
```

## FANZA 同人の構造

### url

```js
`https://www.dmm.co.jp/dc/doujin/-/detail/=/cid=${cid}`
```

### title

```js
const title = document.querySelector('.productTitle__txt')
const sale = title.querySelector('span')
title.removeChild(sale)
const titleText = title.textContent.trim()
```

### circle

```js
const circleText = document.querySelector('.circleName__txt').textContent
```

## DLsite maniax の構造

### url

```js
`https://www.dlsite.com/maniax/work/=/product_id/${productId}.html`
```

### title

```js
const title = document.querySelector('#work_name').textContent
```

### circle

```js
const circle = document.querySelector('.c-productInfo__makerName').textContent
```
