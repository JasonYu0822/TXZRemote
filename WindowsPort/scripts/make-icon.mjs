import { mkdir } from 'node:fs/promises'
import { resolve } from 'node:path'
import sharp from 'sharp'
import pngToIco from 'png-to-ico'

const root = resolve(import.meta.dirname, '..')
const svg = resolve(root, 'build/icon.svg')
const png = resolve(root, 'build/icon.png')
const ico = resolve(root, 'build/icon.ico')

await mkdir(resolve(root, 'build'), { recursive: true })
await sharp(svg, { density: 384 }).resize(512, 512).png().toFile(png)
const sizes = [16, 24, 32, 48, 64, 128, 256]
const frames = []
for (const size of sizes) {
  const frame = resolve(root, `build/icon-${size}.png`)
  await sharp(svg, { density: 384 }).resize(size, size).png().toFile(frame)
  frames.push(frame)
}
const buffer = await pngToIco(frames)
const { writeFile } = await import('node:fs/promises')
await writeFile(ico, buffer)
console.log(`icon ${ico}`)

