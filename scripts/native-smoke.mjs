#!/usr/bin/env node
/**
 * 原生框选器的离线冒烟测试（不需要 DSH 跑起来）。
 *
 *   node scripts/native-smoke.mjs
 *
 * 覆盖：
 *   1. version / freeze / crop / capture --rect 的退出码与 JSON 契约；
 *   2. PNG 尺寸与「裁剪区域 = 指定矩形」；
 *   3. 交互式框选的超时取消路径（不碰鼠标，等它自己超时）；
 *   4. Windows 专属：hide 模式真的能把目标窗口从画面里摘掉——用一个纯洋红色
 *      的夹具窗口，keep 截到的是洋红、hide 截到的不是洋红（像素级判定）；
 *   5. 连续拖动再缩小选区，验证松手前的明暗和松手后的裁剪。
 *
 * macOS 上没有夹具窗口这一段：那边的「隐藏窗口」走 ScreenCaptureKit 的
 * 「抓窗口之下」通道，本来就不可能截到自己，Windows 的「移到屏幕外」才需要
 * 这条回归保护。
 */
import { spawn } from 'node:child_process'
import { existsSync, mkdtempSync, readFileSync, rmSync } from 'node:fs'
import os from 'node:os'
import path from 'node:path'
import { fileURLToPath } from 'node:url'
import { __internals } from '../index.js'
import { averageColor, decodePng } from './lib/png.mjs'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const IS_WIN = process.platform === 'win32'
const work = mkdtempSync(path.join(os.tmpdir(), 'dsh-screenshot-smoke-'))

const failures = []
const checks = []
function check(condition, message) {
  checks.push(message)
  if (!condition) failures.push(message)
  console.log(`${condition ? 'ok  ' : 'FAIL'}  ${message}`)
}

/**
 * 跑一次框选器，收集 stdout/stderr 与最后一行 JSON。
 * @param {string} executable 可执行文件。
 * @param {readonly string[]} args 参数。
 * @param {number} timeoutMs 超时。
 * @returns {Promise<{ code: number|null, stdout: string, stderr: string, events: Record<string, unknown>[], last: Record<string, unknown>|null }>} 结果。
 */
function run(executable, args, timeoutMs = 120_000) {
  return new Promise((resolve) => {
    const child = spawn(executable, args, { stdio: ['ignore', 'pipe', 'pipe'] })
    let stdout = ''
    let stderr = ''
    const timer = setTimeout(() => child.kill('SIGKILL'), timeoutMs)
    child.stdout.on('data', (chunk) => {
      stdout += chunk
    })
    child.stderr.on('data', (chunk) => {
      stderr += chunk
    })
    child.on('error', (error) => {
      clearTimeout(timer)
      resolve({ code: null, stdout, stderr: stderr + String(error), events: [], last: null })
    })
    child.on('close', (code) => {
      clearTimeout(timer)
      const events = []
      let last = null
      for (const line of stdout.split('\n')) {
        const trimmed = line.trim()
        if (trimmed.startsWith('{') === false) continue
        try {
          const value = JSON.parse(trimmed)
          if (value !== null && typeof value === 'object') {
            last = value
            if (typeof value.event === 'string') events.push(value)
          }
        } catch {
          // 不是完整 JSON 行。
        }
      }
      resolve({ code, stdout, stderr, events, last })
    })
  })
}

function isMagenta(color) {
  return color.r > 200 && color.g < 60 && color.b > 200
}

/* ---------------------------------------------------------------- *
 * 0. 编译
 * ---------------------------------------------------------------- */

const prepared = await __internals.ensureHelper()
check(prepared.ok === true, `原生框选器可用${prepared.built === true ? '（本次编译）' : '（命中缓存）'}：${prepared.path ?? prepared.message ?? ''}`)
if (prepared.ok !== true) {
  console.error(prepared.message ?? '')
  process.exit(1)
}
const helper = prepared.path ?? __internals.BINARY_PATH

/* ---------------------------------------------------------------- *
 * 1. 基本契约
 * ---------------------------------------------------------------- */

const version = await run(helper, ['version'])
check(version.code === 0, 'version 退出码 0')
check(version.last?.ok === true, 'version 返回 ok')
check(version.last?.platform === process.platform, `version 报告平台 ${String(version.last?.platform)}`)

const freezePath = path.join(work, 'freeze.png')
const freeze = await run(helper, ['freeze', '--out', freezePath])
check(freeze.code === 0, 'freeze 退出码 0')
check(existsSync(freezePath), 'freeze 写出了 PNG')
if (existsSync(freezePath)) {
  const image = decodePng(readFileSync(freezePath))
  check(image.width > 0 && image.height > 0, `freeze 尺寸 ${image.width}×${image.height}`)
}

const cropRect = { x: 12, y: 12, width: 96, height: 64 }
const cropPath = path.join(work, 'crop.png')
const crop = await run(helper, ['crop', '--out', cropPath, '--rect', `${cropRect.x},${cropRect.y},${cropRect.width},${cropRect.height}`])
check(crop.code === 0, 'crop 退出码 0')
if (existsSync(cropPath)) {
  const image = decodePng(readFileSync(cropPath))
  check(image.width === cropRect.width && image.height === cropRect.height, `crop 尺寸 ${image.width}×${image.height} 等于请求的 ${cropRect.width}×${cropRect.height}`)
}

const keepPath = path.join(work, 'keep.png')
const keep = await run(helper, ['capture', '--mode', 'keep', '--out', keepPath, '--rect', `${cropRect.x},${cropRect.y},${cropRect.width},${cropRect.height}`])
check(keep.code === 0, 'capture --rect 退出码 0')
check(keep.last?.ok === true && keep.last?.hidden === false, 'keep 模式不隐藏窗口')
check(keep.events.some((event) => event.event === 'capture'), 'capture 事件已上报')
check(keep.events.some((event) => event.event === 'overlays-ready'), 'overlays-ready 事件已上报')

/* ---------------------------------------------------------------- *
 * 2. 交互式框选的超时取消（不需要鼠标）
 * ---------------------------------------------------------------- */

const startedAt = Date.now()
const timedOut = await run(helper, ['capture', '--mode', 'keep', '--out', path.join(work, 'never.png'), '--timeout-ms', '5000'])
const elapsed = Date.now() - startedAt
check(timedOut.code === 2, `超时取消退出码 2（实际 ${String(timedOut.code)}，耗时 ${elapsed}ms）`)
check(timedOut.last?.ok === false && timedOut.last?.reason === 'timeout', '超时返回 reason=timeout')

/* ---------------------------------------------------------------- *
 * 3. Windows：hide 模式真的把目标窗口摘掉
 * ---------------------------------------------------------------- */

if (IS_WIN) {
  const csc = __internals.findCsc()
  check(csc !== null, '找到系统 csc.exe')
  const fixtureExe = path.join(work, 'fixture.exe')
  const dragExe = path.join(work, 'drag-preview.exe')
  const fixtureSource = path.join(root, 'scripts', 'fixtures', 'solid-window.cs')
  if (csc !== null) {
    const compile = await run(csc, ['/nologo', '/target:winexe', `/out:${fixtureExe}`, fixtureSource])
    check(compile.code === 0, '夹具窗口编译通过')
    const dragSource = path.join(root, 'scripts', 'fixtures', 'drag-preview.cs')
    const dragBuild = await run(csc, ['/nologo', '/target:exe', `/out:${dragExe}`, dragSource])
    check(dragBuild.code === 0, `拖动测试编译通过 ${dragBuild.stdout.trim()}`)
  }

  if (existsSync(fixtureExe)) {
    const fixture = spawn(fixtureExe, ['300', '300', '480', '320'], { stdio: ['ignore', 'pipe', 'pipe'] })
    const fixturePid = fixture.pid
    try {
      await new Promise((resolve) => setTimeout(resolve, 1500))
      const windowInfo = await run(helper, ['window', '--pid', String(fixturePid)])
      check(windowInfo.last?.ok === true, 'window 子命令找到夹具窗口')
      const rect = windowInfo.last ?? {}
      if (typeof rect.x === 'number') {
        const rectArg = `${rect.x},${rect.y},${rect.width},${rect.height}`
        const keepFixture = path.join(work, 'fixture-keep.png')
        const keepResult = await run(helper, ['capture', '--mode', 'keep', '--out', keepFixture, '--rect', rectArg])
        check(keepResult.code === 0 && existsSync(keepFixture), '夹具 keep 截图成功')
        if (existsSync(keepFixture)) {
          const color = averageColor(decodePng(readFileSync(keepFixture)))
          check(isMagenta(color), `keep 截图是洋红色（平均 r=${Math.round(color.r)} g=${Math.round(color.g)} b=${Math.round(color.b)}）`)
        }

        if (existsSync(dragExe)) {
          const file = path.join(work, 'drag.png')
          const drag = await run(dragExe, [helper, file, String(rect.x), String(rect.y)], 15_000)
          check(drag.code === 0 && existsSync(file), `连续拖动和回缩时选区明暗正确 ${drag.stderr.trim()}`)
          check(drag.last?.rect?.x === rect.x + 40 && drag.last?.rect?.y === rect.y + 40, '拖动起点与虚拟桌面上的截图坐标一致')
          if (existsSync(file)) {
            const image = decodePng(readFileSync(file))
            check(image.width === 128 && image.height === 80 && isMagenta(averageColor(image)), '松手后得到 128×80 的洋红色截图')
          }
        }

        const hideFixture = path.join(work, 'fixture-hide.png')
        const hideResult = await run(helper, ['capture', '--mode', 'hide', '--pid', String(fixturePid), '--out', hideFixture, '--rect', rectArg])
        check(hideResult.code === 0 && existsSync(hideFixture), '夹具 hide 截图成功')
        check(hideResult.last?.hidden === true, `hide 模式确认窗口被移出画面（方式 ${String(hideResult.last?.hiddenBy)}）`)
        if (existsSync(hideFixture)) {
          const color = averageColor(decodePng(readFileSync(hideFixture)))
          check(isMagenta(color) === false, `hide 截图不再是洋红色（平均 r=${Math.round(color.r)} g=${Math.round(color.g)} b=${Math.round(color.b)}）`)
        }
      }
    } finally {
      if (fixture.exitCode === null && fixture.signalCode === null) {
        const closed = new Promise((resolve) => fixture.once('close', resolve))
        if (fixture.kill()) await closed
      }
    }
  }
}

try {
  // Windows 上夹具进程刚退出时句柄可能还没释放，重试几次再放弃。
  rmSync(work, { recursive: true, force: true, maxRetries: 5, retryDelay: 200 })
} catch {
  console.warn(`（临时目录留着没删：${work}）`)
}

if (failures.length > 0) {
  console.error(`\nnative smoke failed (${failures.length}/${checks.length})`)
  for (const failure of failures) console.error(`  ✗ ${failure}`)
  process.exitCode = 1
} else {
  console.log(`\nnative smoke passed (${checks.length} checks)`)
}
