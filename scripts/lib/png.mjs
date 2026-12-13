/**
 * 极简 PNG 解码（只覆盖本插件自己写出来的格式：非隔行、8 位、灰度/RGB/RGBA）。
 * 完全无依赖，靠 node:zlib 解压。冒烟测试靠它按像素判定截图内容。
 */
import { inflateSync } from 'node:zlib'

/**
 * @typedef {{ width: number, height: number, channels: number, pixels: Buffer }} DecodedPng
 */

/**
 * 解码 PNG。
 * @param {Buffer} buffer PNG 字节。
 * @returns {DecodedPng} 解码结果。
 */
export function decodePng(buffer) {
  if (buffer.readUInt32BE(0) !== 0x89504e47) throw new Error('不是 PNG')
  let offset = 8
  let width = 0
  let height = 0
  let colorType = 0
  let bitDepth = 0
  let interlace = 0
  const idat = []
  while (offset + 8 <= buffer.length) {
    const length = buffer.readUInt32BE(offset)
    const type = buffer.toString('ascii', offset + 4, offset + 8)
    const data = buffer.subarray(offset + 8, offset + 8 + length)
    if (type === 'IHDR') {
      width = data.readUInt32BE(0)
      height = data.readUInt32BE(4)
      bitDepth = data[8]
      colorType = data[9]
      interlace = data[12]
    } else if (type === 'IDAT') {
      idat.push(data)
    } else if (type === 'IEND') {
      break
    }
    offset += 12 + length
  }
  const channels = colorType === 6 ? 4 : colorType === 2 ? 3 : colorType === 0 ? 1 : 0
  if (bitDepth !== 8 || channels === 0 || interlace !== 0) throw new Error('不支持的 PNG 格式')
  const raw = inflateSync(Buffer.concat(idat))
  const stride = width * channels
  const pixels = Buffer.alloc(stride * height)
  for (let row = 0; row < height; row += 1) {
    const filter = raw[row * (stride + 1)]
    const source = raw.subarray(row * (stride + 1) + 1, row * (stride + 1) + 1 + stride)
    const target = pixels.subarray(row * stride, row * stride + stride)
    const prior = row === 0 ? null : pixels.subarray((row - 1) * stride, row * stride)
    for (let index = 0; index < stride; index += 1) {
      const left = index >= channels ? target[index - channels] : 0
      const up = prior === null ? 0 : prior[index]
      const upLeft = prior === null || index < channels ? 0 : prior[index - channels]
      let value = source[index]
      switch (filter) {
        case 0:
          break
        case 1:
          value += left
          break
        case 2:
          value += up
          break
        case 3:
          value += Math.floor((left + up) / 2)
          break
        case 4: {
          const estimate = left + up - upLeft
          const leftDistance = Math.abs(estimate - left)
          const upDistance = Math.abs(estimate - up)
          const upLeftDistance = Math.abs(estimate - upLeft)
          value += leftDistance <= upDistance && leftDistance <= upLeftDistance
            ? left
            : upDistance <= upLeftDistance ? up : upLeft
          break
        }
        default:
          throw new Error(`未知 PNG 滤波器 ${filter}`)
      }
      target[index] = value & 0xff
    }
  }
  return { width, height, channels, pixels }
}

/**
 * 平均颜色。
 * @param {DecodedPng} image 图像。
 * @returns {{ r: number, g: number, b: number }} 平均值。
 */
export function averageColor(image) {
  let r = 0
  let g = 0
  let b = 0
  const count = image.width * image.height
  for (let index = 0; index < count; index += 1) {
    const base = index * image.channels
    r += image.pixels[base]
    g += image.pixels[base + 1]
    b += image.pixels[base + 2]
  }
  return { r: r / count, g: g / count, b: b / count }
}
