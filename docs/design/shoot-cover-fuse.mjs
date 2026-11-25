/**
 * 视频封面（融合版）出图 —— Playwright 驱动系统 Edge，1920×1080
 * 用法：node shoot-cover-fuse.mjs
 * 说明：Edge 158 的 --headless=new --screenshot 在本机会报
 *       "Multiple targets are not supported in headless mode"（exit 13）不产图，
 *       所以统一走 CDP 的 Playwright。依赖复用 Tengri 的 node_modules，不新增。
 */
import path from 'node:path'
import { createRequire } from 'node:module'

const require = createRequire(import.meta.url)
const { chromium } = require('playwright-core')

const HERE = 'D:/sptEdior/SENTINEL-Min/docs/design'
const EDGE = 'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe'

const browser = await chromium.launch({ executablePath: EDGE, headless: true })
const page = await browser.newPage({ viewport: { width: 1920, height: 1080 }, deviceScaleFactor: 1 })
await page.goto(`file:///${HERE}/video-cover-fuse.html`, { waitUntil: 'load' })
await page.waitForTimeout(400)
const out = path.join(HERE, 'video-cover-fuse.png')
await page.screenshot({ path: out })
const box = await page.evaluate(() => ({ w: document.body.scrollWidth, h: document.body.scrollHeight }))
console.log(`fuse ${box.w}x${box.h} -> ${out}`)
await browser.close()
