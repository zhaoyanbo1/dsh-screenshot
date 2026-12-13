#!/usr/bin/env node
/**
 * 编译当前平台的原生框选器，并打印产物路径。
 *
 * 和插件运行时走的是同一条路径（index.js 的 ensureHelper），所以它也是一个
 * 「换机器后能不能跑」的快速体检：
 *
 *   node scripts/native-build.mjs
 *   node scripts/native-build.mjs --force     # 丢掉缓存重新编译
 *
 * macOS 需要 Xcode / 命令行工具（swiftc），Windows 用系统自带的 .NET Framework
 * 编译器（csc.exe），都不需要额外安装 SDK。
 */
import { existsSync, rmSync } from 'node:fs'
import path from 'node:path'
import { __internals } from '../index.js'

const force = process.argv.includes('--force')
if (force) {
  for (const target of [__internals.BINARY_PATH]) {
    if (existsSync(target)) {
      rmSync(target, { force: true })
      console.log(`removed ${target}`)
    }
  }
}

const prepared = await __internals.ensureHelper()
if (prepared.ok === true) {
  const action = prepared.built === true ? 'compiled' : 'cached'
  console.log(`${action}: ${prepared.path ?? __internals.BINARY_PATH}`)
  console.log(`source:  ${__internals.SOURCE_PATH}`)
  console.log(`cache:   ${path.dirname(__internals.CACHE_ROOT)}`)
  process.exitCode = 0
} else {
  console.error(`native helper unavailable (${prepared.reason ?? 'unknown'}):`)
  console.error(prepared.message ?? '')
  process.exitCode = 1
}
