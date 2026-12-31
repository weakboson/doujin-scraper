import { checkResponse, formatName, type Scraper } from './scraper'

const scrapeDlsite: Scraper = async (page, id) => {
  checkResponse(await page.goto(
    `https://www.dlsite.com/maniax/work/=/product_id/${id}.html`,
    { waitUntil: 'domcontentloaded' }))

  const { artist, circle, title } = await page.evaluate(() => {
    const text = (el: Element | null | undefined) => el?.textContent?.trim() || null
    // 「作者」欄。複数人は " / " でつなぐ
    const key = Array.from(document.querySelectorAll('.c-productInfo__key, #work_outline th'))
      .find(el => text(el) === '作者')
    const value = key?.nextElementSibling
    const names = Array.from(value?.querySelectorAll('a') ?? []).map(text).filter(Boolean)
    return {
      artist: names.join(' / ') || text(value),
      circle: text(document.querySelector('.c-productInfo__makerName, .maker_name')),
      title: text(document.querySelector('#work_name'))
    }
  })
  return formatName(page, artist ?? circle, title)
}

export default scrapeDlsite
