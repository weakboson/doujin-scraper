import puppeteer, { type Browser, type HTTPResponse, type LaunchOptions, type Page } from 'puppeteer-core'

/** notfound: 作品ページがない / network: 接続の問題 / error: それ以外(ページ構成の変更など) */
export type FailureKind = 'notfound' | 'network' | 'error'

export class ScrapeError extends Error {
  constructor(readonly kind: FailureKind, message: string) {
    super(message)
  }
}

export type Scraper = (page: Page, id: string) => Promise<string>

const PAGE_TIMEOUT = 60_000
// 必要な情報は最初のHTMLに含まれるので、それ以外は読み込まない
const BLOCKED = new Set(['image', 'stylesheet', 'font', 'media', 'script', 'xhr', 'fetch'])

export function launchBrowser(): Promise<Browser> {
  const options: LaunchOptions = { headless: true, args: ['--disable-gpu', '--mute-audio'] }
  if (process.env.CHROME_PATH) {
    options.executablePath = process.env.CHROME_PATH
  } else {
    options.channel = 'chrome'
  }
  return puppeteer.launch(options)
}

export async function scrape(browser: Browser, scraper: Scraper, id: string): Promise<string> {
  const page = await browser.newPage()
  try {
    page.setDefaultTimeout(PAGE_TIMEOUT)
    await page.setRequestInterception(true)
    page.on('request', request => {
      const done = BLOCKED.has(request.resourceType()) ? request.abort() : request.continue()
      done.catch(() => { /* ページを閉じた後のリクエスト */ })
    })
    return await scraper(page, id)
  } catch (e) {
    if (e instanceof ScrapeError) throw e
    const message = e instanceof Error ? e.message : String(e)
    throw new ScrapeError(/net::ERR_/.test(message) ? 'network' : 'error', message)
  } finally {
    await page.close().catch(() => { /* ブラウザが先に落ちた場合 */ })
  }
}

export function checkResponse(response: HTTPResponse | null): void {
  const status = response?.status() ?? 0
  if (status === 404 || status === 410) throw new ScrapeError('notfound', `作品ページがありません (HTTP ${status})`)
  if (status === 429 || status >= 500) throw new ScrapeError('network', `サイトが応答できない状態です (HTTP ${status})`)
  if (status >= 400) throw new ScrapeError('error', `HTTP ${status}`)
}

export async function formatName(page: Page, author: string | null, title: string | null): Promise<string> {
  const clean = (s: string | null) => (s ?? '').replace(/\s+/g, ' ').trim()
  const a = clean(author)
  const t = clean(title)
  if (!a || !t) {
    const missing = [!a && 'サークル/作者', !t && 'タイトル'].filter(Boolean).join('と')
    throw new ScrapeError('error', `${missing}を読み取れません (${page.url()} 「${await page.title()}」)`)
  }
  return `[${a}]${t}`
}
