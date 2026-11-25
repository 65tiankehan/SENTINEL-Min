/**
 * 视频封面出图（Playwright 驱动系统 Edge，1920×1080）
 * 用法：node shoot-cover.mjs [variant...]
 * 依赖：复用 D:\TengriQaghan\tengriqaghan\node_modules 的 playwright-core（不新增依赖）
 * 为什么不用 msedge --headless --screenshot：
 *   Edge 158 的新 headless 在该命令行组合下会报
 *   "Multiple targets are not supported in headless mode"（exit 13），不产图；
 *   走 CDP 的 Playwright 稳定。
 */
import path from 'node:path'
import { createRequire } from 'node:module'

const require = createRequire(import.meta.url)
const { chromium } = require('playwright-core')

const HTML = 'D:/sptEdior/SENTINEL-Min/docs/design/video-cover.html'
const OUT = 'D:/sptEdior/SENTINEL-Min/docs/design'
const EDGE = 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe'

const variants = process.argv.slice(2)
const list = variants.length ? variants : ['min', 'family']

const browser = await chromium.launch({ executablePath: EDGE, headless: true })
for (const v of list) {
  const page = await browser.newPage({ viewport: { width: 1920, height: 1080 }, deviceScaleFactor: 1 })
  await page.goto(`file:///${HTML}?p=${v}`, { waitUntil: 'load' })
  await page.waitForTimeout(500)
  const p = path.join(OUT, `video-cover-${v}.png`)
  await page.screenshot({ path: p })
  const box = await page.evaluate(() => ({ w: document.body.scrollWidth, h: document.body.scrollHeight }))
  console.log(`${v}  ${box.w}x${box.h}  -> ${p}`)
  await page.close()
}
await browser.close()
