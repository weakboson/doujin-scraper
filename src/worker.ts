/**
 * 常駐アプリから使う取得処理。
 * 標準入力でIDを1行受け取るたびに、結果のJSONを1行返す。標準入力が閉じたらChromeを閉じて終わる。
 */
import type { Browser } from 'puppeteer-core'
import * as readline from 'node:readline'
import scrapeDlsite from './dlsite-scraper'
import scrapeFanza from './doujin-scraper'
import { launchBrowser, scrape, ScrapeError, type Scraper } from './scraper'

function scraperFor(id: string): Scraper {
  if (/^RJ\d+$/.test(id)) return scrapeDlsite
  if (/^d_\d+$/.test(id)) return scrapeFanza
  throw new ScrapeError('error', `対応していないIDです: ${id}`)
}

async function main(): Promise<void> {
  let browser: Browser | undefined
  try {
    for await (const line of readline.createInterface({ input: process.stdin })) {
      const id = line.trim()
      if (!id) continue
      try {
        const scraper = scraperFor(id)
        if (!browser?.connected) browser = await launchBrowser()
        console.log(JSON.stringify({ id, name: await scrape(browser, scraper, id) }))
      } catch (e) {
        // ScrapeError以外はChromeの起動失敗など、作品と関係のない問題
        const kind = e instanceof ScrapeError ? e.kind : 'fatal'
        console.log(JSON.stringify({ id, kind, error: e instanceof Error ? e.message : String(e) }))
      }
    }
  } finally {
    await browser?.close()
  }
}

main().catch(e => { console.error(e); process.exit(1) })
