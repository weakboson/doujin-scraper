import { runCli } from './cli'
import scrapeDlsite from './dlsite-scraper'

runCli(scrapeDlsite, 'data/dlsite-failed.log').catch(e => { console.error(e); process.exit(1) })
