import { checkResponse, formatName, type Scraper } from './scraper'

const scrapeFanza: Scraper = async (page, cid) => {
  checkResponse(await page.goto(
    `https://www.dmm.co.jp/dc/doujin/-/detail/=/cid=${cid}/`,
    { waitUntil: 'domcontentloaded' }))

  if (page.url().includes('age_check')) {
    // クラス名は頻繁に変わるので、リンク先で「はい」を選ぶ
    const [response] = await Promise.all([
      page.waitForNavigation({ waitUntil: 'domcontentloaded' }),
      page.$eval('a[href*="declared=yes"]', a => (a as HTMLAnchorElement).click())
    ])
    checkResponse(response)
  }

  const { circle, title } = await page.evaluate(() => {
    const heading = document.querySelector('.productTitle__txt')?.cloneNode(true) as Element | undefined
    heading?.querySelectorAll('span').forEach(span => span.remove()) // 【50%OFF】など
    return {
      circle: document.querySelector('.circleName__txt')?.textContent ?? null,
      title: heading?.textContent ?? null
    }
  })
  return formatName(page, circle, title)
}

export default scrapeFanza
