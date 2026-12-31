import { runCli } from './cli'
import scrapeFanza from './doujin-scraper'

runCli(scrapeFanza, 'data/dmm-failed.log').catch(e => { console.error(e); process.exit(1) })
