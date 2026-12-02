/**
 * 渲染设计稿 HTML → PNG（Playwright + 系统 Edge，走 CDP）
 * 用法：node shoot-board.mjs <html名> [宽] [高]
 *   node shoot-board.mjs panel-dark-board-v9-bullet 1800 1180
 * 说明：msedge --headless=new --screenshot 在本机会静默不出图，统一走这里。
 */
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { createRequire } from 'node:module'

const HERE = path.dirname(fileURLToPath(import.meta.url))
const require = createRequire(import.meta.url)
const { chromium } = require('playwright')

const name = process.argv[2]
const width = Number(process.argv[3] || 1800)
const height = Number(process.argv[4] || 1180)
if (!name) {
  console.error('用法: node shoot-board.mjs <html名不带后缀> [宽] [高]')
  process.exit(1)
}

const file = path.join(HERE, name + '.html')
const out = path.join(HERE, name + '.png')

const browser = await chromium.launch({ channel: 'msedge', headless: true })
const page = await browser.newPage({ viewport: { width, height }, deviceScaleFactor: 1 })
await page.goto('file:///' + file.replace(/\\/g, '/'), { waitUntil: 'load' })
await page.waitForTimeout(400)
const box = await page.evaluate(() => {
  const b = document.body
  return { w: Math.ceil(b.scrollWidth), h: Math.ceil(Math.max(b.scrollHeight, document.documentElement.scrollHeight)) }
})
await page.setViewportSize({ width: Math.max(width, box.w), height: Math.max(200, box.h) })
await page.waitForTimeout(200)
await page.screenshot({ path: out, fullPage: true })
await browser.close()

const fs = await import('node:fs')
const st = fs.statSync(out)
console.log(`${name}  ${box.w}x${box.h}  -> ${out}  ${st.size} B`)
