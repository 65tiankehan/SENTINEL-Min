/**
 * 安装器三语预览：把 ui/index.html 放到 520×448 里截图，用来核对
 * 英文/俄语会不会因为文案变长把按钮挤爆、标题折行。
 *
 * 做法：注入一个假的 window.__TAURI__，让页面以为自己在真安装器里（detect_path 返回全绿），
 * 然后按语言各截几张。真机上的字体（微软雅黑 / Segoe UI）这里用系统字体近似，宽度是准的。
 *
 * 用法：node shoot-installer-i18n.mjs
 * 产物：_diag/installer-{lang}-{view}.png
 */
import path from 'node:path'
import fs from 'node:fs'
import { fileURLToPath } from 'node:url'
import { createRequire } from 'node:module'

const HERE = path.dirname(fileURLToPath(import.meta.url))
const HTML = 'file:///' + path.join(HERE, '..', '..', 'installer', 'ui', 'index.html').replace(/\\/g, '/')
const OUT = path.join(HERE, '..', '..', '..', '_diag')
fs.mkdirSync(OUT, { recursive: true })

const require = createRequire(import.meta.url)
const { chromium } = require('playwright')

const SEED = {
  root: 'E:\\EFT',
  has_game: true,
  has_bepinex: true,
  has_server_root: true,
  has_bigbrain: true,
  installed: true,
  message: '环境正常 / All checks passed / Всё в порядке'
}

const LANGS = ['zh', 'en', 'ru']
const VIEWS = ['viewReady', 'viewUninstall']

const browser = await chromium.launch({ channel: 'msedge', headless: true })

for (const lang of LANGS) {
  const page = await browser.newPage({ viewport: { width: 520, height: 448 }, deviceScaleFactor: 2 })
  await page.addInitScript(({ lang, seed }) => {
    try { localStorage.setItem('sentinel-min.lang', lang) } catch (e) {}
    window.__TAURI__ = {
      core: {
        invoke: async (cmd, args) => {
          if (cmd === 'system_lang') return 'zh-CN'
          if (cmd === 'product_info') return { version: '0.1.25' }
          if (cmd === 'load_state') return { introSeen: true, lastRoot: seed.root }
          if (cmd === 'detect_path') return seed
          if (cmd === 'uninstall') return { ok: true, files: ['BepInEx/plugins/SENTINEL.Min', 'SPT_Runtime/user/mods/SENTINEL.Min.Server'], message: '' }
          return true
        }
      },
      dialog: { open: async () => '' }
    }
  }, { lang, seed: SEED })

  await page.goto(HTML, { waitUntil: 'load' })
  await page.waitForTimeout(500)

  for (const view of VIEWS) {
    await page.evaluate((v) => {
      document.querySelectorAll('.view').forEach((el) => el.classList.toggle('on', el.id === v))
    }, view)
    await page.waitForTimeout(120)
    const file = path.join(OUT, `installer-${lang}-${view.replace('view', '').toLowerCase()}.png`)
    await page.screenshot({ path: file })
    console.log(`${lang}/${view} -> ${path.basename(file)}`)
  }
  await page.close()
}

await browser.close()
