import { appendFileSync } from 'node:fs'
import * as readline from 'node:readline'
import { launchBrowser, scrape, ScrapeError, type Scraper } from './scraper'

/** 標準入力のIDを順に取得し、`ID\t名前` を出力する。失敗した分は記録して次へ進む */
export async function runCli(scraper: Scraper, failureLog: string): Promise<void> {
  const ids: string[] = []
  for await (const line of readline.createInterface({ input: process.stdin })) {
    if (line.trim()) ids.push(line.trim())
  }
  if (ids.length === 0) return

  let failures = 0
  const browser = await launchBrowser()
  try {
    for (const id of ids) {
      try {
        console.log(`${id}\t${await scrape(browser, scraper, id)}`)
      } catch (e) {
        failures++
        const kind = e instanceof ScrapeError ? e.kind : 'error'
        const message = (e instanceof Error ? e.message : String(e)).replace(/\s+/g, ' ')
        appendFileSync(failureLog, `${new Date().toISOString()}\t${id}\t${kind}\t${message}\n`)
        console.error(`${id}: ${message}`)
      }
    }
  } finally {
    await browser.close()
  }
  if (failures > 0) console.error(`${ids.length}件中${failures}件失敗 (${failureLog})`)
}
