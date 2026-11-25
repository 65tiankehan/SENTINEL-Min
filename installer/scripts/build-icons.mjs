/**
 * SENTINEL MIN 图标批量生成（2026-11-25）
 *
 * 源：docs/design/brand/sentinel-min-icon.svg（与 D:\TengriQaghan 同一套设计语言）
 * 产物：
 *   installer/src-tauri/icons/icon.png            512（Tauri 源图）
 *   installer/src-tauri/icons/icon-512.png        512
 *   installer/src-tauri/icons/128x128@2x.png      256
 *   installer/src-tauri/icons/128x128.png         128
 *   installer/src-tauri/icons/icon-64.png          64
 *   installer/src-tauri/icons/32x32.png            32
 *   installer/src-tauri/icons/icon.ico            16/24/32/48/64/128/256 多尺寸
 *   docs/design/brand/sentinel-min-icon-{1024,512,256}.png
 *
 * 小尺寸补偿（照 Tengri 的做法）：≤24px 时投影减轻、字形放大，
 * 否则任务栏/标题栏尺寸下会糊成一团。
 *
 * 依赖来自本机另一工程（不新增依赖）：sharp、png-to-ico
 * 用法：node installer/scripts/build-icons.mjs
 */
import fs from 'node:fs'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { createRequire } from 'node:module'

const HERE = path.dirname(fileURLToPath(import.meta.url))
const ROOT = path.resolve(HERE, '..', '..')
const SVG_PATH = path.join(ROOT, 'docs', 'design', 'brand', 'sentinel-min-icon.svg')
const ICON_DIR = path.join(ROOT, 'installer', 'src-tauri', 'icons')
const BRAND_DIR = path.join(ROOT, 'docs', 'design', 'brand')

const require = createRequire(import.meta.url)
const sharp = require('sharp')
const pngToIcoMod = require('png-to-ico')
const pngToIco = pngToIcoMod.default || pngToIcoMod

const ICO_SIZES = [16, 24, 32, 48, 64, 128, 256]
const SMALL_MAX = 24

/** 小尺寸补偿版：投影减轻 60%、字形加粗放大 12%（否则 16px 下只剩一团橙） */
function smallVariant(svg) {
  return svg
    .replace('dy="18" stdDeviation="18" flood-color="#3a1400" flood-opacity="0.42"',
             'dy="6" stdDeviation="7" flood-color="#3a1400" flood-opacity="0.26"')
    .replace(/stroke-width="96"/g, 'stroke-width="108"')
    .replace('M 348 674 V 380 L 512 566 L 676 380 V 674',
             'M 342 678 V 374 L 512 574 L 682 374 V 678')
}

async function render(svgSource, size) {
  return sharp(Buffer.from(svgSource))
    .resize(size, size, { fit: 'contain', background: { r: 0, g: 0, b: 0, alpha: 0 } })
    .png({ compressionLevel: 9 })
    .toBuffer()
}

async function main() {
  const svg = fs.readFileSync(SVG_PATH, 'utf8')
  const svgSmall = smallVariant(svg)
  fs.mkdirSync(ICON_DIR, { recursive: true })
  fs.mkdirSync(BRAND_DIR, { recursive: true })

  const png = {}
  for (const size of ICO_SIZES.concat([512, 1024])) {
    png[size] = await render(size <= SMALL_MAX ? svgSmall : svg, size)
  }

  const put = (file, buf) => fs.writeFileSync(file, buf)
  put(path.join(ICON_DIR, 'icon.png'), png[512])
  put(path.join(ICON_DIR, 'icon-512.png'), png[512])
  put(path.join(ICON_DIR, '128x128@2x.png'), png[256])
  put(path.join(ICON_DIR, '128x128.png'), png[128])
  put(path.join(ICON_DIR, 'icon-64.png'), png[64])
  put(path.join(ICON_DIR, '32x32.png'), png[32])

  put(path.join(BRAND_DIR, 'sentinel-min-icon-1024.png'), png[1024])
  put(path.join(BRAND_DIR, 'sentinel-min-icon-512.png'), png[512])
  put(path.join(BRAND_DIR, 'sentinel-min-icon-256.png'), png[256])

  const ico = await pngToIco(ICO_SIZES.map((s) => png[s]))
  put(path.join(ICON_DIR, 'icon.ico'), ico)

  const kb = (b) => (b.length / 1024).toFixed(1) + ' KB'
  console.log('icon.png           512  ' + kb(png[512]))
  console.log('icon.ico         ' + ICO_SIZES.join('/') + '  ' + kb(ico))
  console.log('brand/1024         1024 ' + kb(png[1024]))
  console.log('brand/512          512  ' + kb(png[512]))
  console.log('brand/256          256  ' + kb(png[256]))
}

main().catch((e) => {
  console.error(e)
  process.exit(1)
})
