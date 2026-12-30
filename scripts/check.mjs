#!/usr/bin/env node
/**
 * Dependency-free pre-flight check for the published package and its market
 * index. Run locally and in CI before releasing.
 */
import { readFile, stat } from 'node:fs/promises'
import path from 'node:path'
import { fileURLToPath } from 'node:url'

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..')
const failures = []
const checks = []

function check(condition, message) {
  checks.push(message)
  if (!condition) failures.push(message)
}

const readJson = async (relative) => JSON.parse(await readFile(path.join(root, relative), 'utf8'))
const exists = async (relative) => {
  try {
    await stat(path.join(root, relative))
    return true
  } catch {
    return false
  }
}

const manifest = await readJson('package.json')
check(/^dsh-[a-z0-9-]+$/.test(manifest.name), `package name "${manifest.name}" looks like a dsh plugin`)
check(/^\d+\.\d+\.\d+(?:-[0-9A-Za-z.-]+)?$/.test(manifest.version), `version ${manifest.version} is SemVer`)
check(manifest.private !== true, 'package.json does not set private')
check(manifest.license === 'MIT', 'license is MIT')
check(manifest.type === 'module', 'package is an ES module')
check(typeof manifest.repository?.url === 'string', 'repository.url is declared')
check(typeof manifest.homepage === 'string', 'homepage is declared')
check(manifest.engines?.node !== undefined, 'engines.node is declared')
check(manifest.engines?.dsh !== undefined, 'engines.dsh is declared')
check(manifest.engines?.dsh === '^0.3.0-rc.1 || ^0.4.0-rc.2', `engines.dsh (${manifest.engines?.dsh}) allows DSH 0.3.0-rc.1+ on the 0.3 line and 0.4.0-rc.2+ on the 0.4 line`)
check(manifest.dsh?.bundle?.patch === './cordis.patch.yml', 'dsh.bundle.patch points at cordis.patch.yml')
check(Array.isArray(manifest.dsh?.bundle?.platforms) && manifest.dsh.bundle.platforms.includes('darwin'), 'dsh.bundle.platforms declares darwin')
check(Array.isArray(manifest.dsh?.bundle?.platforms) && manifest.dsh.bundle.platforms.includes('win32'), 'dsh.bundle.platforms declares win32')
check(manifest.dsh?.client?.platform === 'web', 'dsh.client.platform is web')

// DSH 0.2 不执行 WebRoute.auth：路由必须显式声明鉴权，引擎范围也必须排除 0.2。
const hostSource = await readFile(path.join(root, 'index.js'), 'utf8')
const clientSource = await readFile(path.join(root, 'client.js'), 'utf8')
check(/webServer\.register\(\{[\s\S]{0,400}?auth:\s*'required'/.test(hostSource), 'index.js registers the web server route with auth required')
check(hostSource.includes(`buildTag: '${manifest.version}'`), `index.js buildTag matches ${manifest.version}`)
check(clientSource.includes(`const CLIENT_VERSION = '${manifest.version}'`), `client.js CLIENT_VERSION matches ${manifest.version}`)

// 两个平台的原生框选器都必须在包里，且命令行契约保持一致。
for (const native of ['native/dsh-snip.swift', 'native/dsh-snip.cs']) {
  check(await exists(native), `${native} exists`)
}
const windowsHelper = await readFile(path.join(root, 'native/dsh-snip.cs'), 'utf8')
for (const command of ['capture', 'freeze', 'crop', 'version']) {
  check(windowsHelper.includes(`"${command}"`), `native/dsh-snip.cs handles the ${command} command`)
}

for (const target of ['.', './client', './cordis.patch.yml', './icon', './package.json']) {
  const exported = manifest.exports?.[target]
  check(typeof exported === 'string' && (await exists(exported)), `exports["${target}"] resolves to an existing file`)
}

const patch = await readFile(path.join(root, 'cordis.patch.yml'), 'utf8')
check(patch.includes(`name: ${manifest.name}`), 'cordis.patch.yml inserts the package name')
check(patch.includes('insert:'), 'cordis.patch.yml is an insert patch')

const locales = ['locale/en.json', 'locale/zh.json']
for (const file of locales) {
  const locale = await readJson(file)
  const detail = locale.meta?.detail
  check(typeof locale.meta?.title === 'string' && locale.meta.title !== '', `${file} has meta.title`)
  check(typeof locale.meta?.description === 'string' && locale.meta.description !== '', `${file} has meta.description`)
  check(typeof detail === 'string' && detail.endsWith('.md') && !detail.startsWith('/') && !detail.split('/').includes('..'), `${file} meta.detail is a relative markdown path`)
  if (typeof detail === 'string') {
    check(await exists(detail), `${file} meta.detail target ${detail} exists`)
    const document = await readFile(path.join(root, detail), 'utf8')
    const images = [...document.matchAll(/!\[[^\]]*\]\(([^)\s]+)\)/g)].map((match) => match[1])
    check(images.length > 0, `${detail} embeds at least one image`)
    for (const image of images) {
      check(!/^(?:https?:|data:)/.test(image), `${detail} image ${image} is relative`)
      check(await exists(path.join(path.dirname(detail), image)), `${detail} image ${image} exists`)
    }
  }
}

for (const file of ['README.md', 'README.zh.md', 'LICENSE', 'docs/DETAIL.md', 'docs/DETAIL.zh.md', 'icon.svg']) {
  check(await exists(file), `${file} exists`)
}
const icon = await stat(path.join(root, 'icon.svg'))
check(icon.size <= 256 * 1024, `icon.svg is ${icon.size} bytes (<= 256 KiB)`)

// 落地页：单文件双语页面，必须和它内嵌的中文词典完全对齐。
const pagePath = 'docs/index.html'
check(await exists(pagePath), `${pagePath} exists`)
if (await exists(pagePath)) {
  const page = await readFile(path.join(root, pagePath), 'utf8')
  check(/<html[^>]*\slang=/.test(page), 'landing page declares a default language')
  check(page.includes(`<small>${manifest.version}</small>`), `landing page shows version ${manifest.version}`)
  const dictBlock = /<script[^>]*id=["']dsh-shot-i18n["'][^>]*>([\s\S]*?)<\/script>/.exec(page)
  check(dictBlock !== null, 'landing page embeds its translation dictionary')

  let dict = null
  if (dictBlock !== null) {
    try {
      dict = JSON.parse(dictBlock[1])
    } catch {
      dict = null
    }
  }
  check(dict !== null && typeof dict === 'object', 'landing page dictionary is valid JSON')

  const marked = new Set()
  for (const match of page.matchAll(/data-i18n(?:-content)?=["']([^"']+)["']/g)) marked.add(match[1])
  check(marked.size >= 100, `landing page marks ${marked.size} translatable strings`)

  if (dict !== null && typeof dict === 'object') {
    const known = new Set(Object.keys(dict))
    const missing = [...marked].filter((key) => known.has(key) === false)
    check(missing.length === 0, `every marked string has a translation (missing: ${missing.slice(0, 6).join(', ') || 'none'})`)
    // 词典里多出来的键只允许被脚本直接引用（如复制提示），不能是死条目。
    const outside = dictBlock === null ? page : page.replace(dictBlock[0], '')
    const unused = [...known].filter((key) => marked.has(key) === false && outside.includes(key) === false)
    check(unused.length === 0, `no unused translations (unused: ${unused.slice(0, 6).join(', ') || 'none'})`)
    const blank = Object.entries(dict).filter(([, value]) => typeof value !== 'string' || value.trim() === '')
    check(blank.length === 0, `every translation is a non-empty string (blank: ${blank.slice(0, 6).map(([key]) => key).join(', ') || 'none'})`)
    // 中文词典里残留纯英文说明漏翻；产品名/版本号这类条目允许保持原样。
    const keepAsIs = new Set(['install.req.win.title'])
    const isRawEnglish = ([key, value]) =>
      keepAsIs.has(key) === false &&
      typeof value === 'string' &&
      /[A-Za-z]{4,}/.test(value) &&
      /[\u4e00-\u9fff]/.test(value) === false &&
      /^[\x00-\x7F\s]*$/.test(value)
    const rawEnglish = Object.entries(dict).filter(isRawEnglish)
    check(rawEnglish.length === 0, `translations are actually translated (english-only: ${rawEnglish.slice(0, 6).map(([key]) => key).join(', ') || 'none'})`)
  }

  for (const match of page.matchAll(/src=["']([^"']*?)["']/g)) {
    const src = match[1]
    if (/^(?:https?:|data:|\/\/)/.test(src)) continue
    check(await exists(path.posix.join('docs', src)), `${pagePath} asset ${src} exists`)
  }
}

// 两份 README 必须能互相切换语言，并且指向落地页和真实存在的仓库文件。
const readmes = { 'README.md': 'README.zh.md', 'README.zh.md': 'README.md' }
for (const [file, other] of Object.entries(readmes)) {
  const doc = await readFile(path.join(root, file), 'utf8')
  const prose = doc.replace(/```[\s\S]*?```/g, '').replace(/`[^`\n]*`/g, '')
  check(prose.includes(`](${other})`), `${file} links to ${other}`)
  check(prose.includes('docs/index.html'), `${file} links to the landing page`)
  for (const match of prose.matchAll(/!?\[[^\]]*\]\(([^)\s]+)\)/g)) {
    const target = match[1].split('#')[0]
    if (target === '' || /^(?:[a-z]+:|\/\/)/.test(target)) continue
    check(await exists(target), `${file} link ${target} resolves`)
  }
}

const index = await readJson('market/index.json')
check(index.format === 1, 'market index uses format 1')
check(typeof index.title?.en === 'string', 'market index title.en is set')
check(Array.isArray(index.plugins) && index.plugins.length > 0, 'market index lists at least one plugin')
const plugin = index.plugins.find((entry) => entry.name === manifest.name)
check(plugin !== undefined, `market index lists ${manifest.name}`)
if (plugin !== undefined) {
  check(typeof plugin.title?.en === 'string', `${manifest.name} has a market title`)
  check(plugin.metadata?.category === 'ui', `${manifest.name} is categorized as ui`)
  check(index.metadata?.categories?.ui !== undefined, 'market index declares the ui category')
  check(plugin.versions.some((version) => version.version === manifest.version), `market index lists version ${manifest.version}`)
  for (const version of plugin.versions) {
    check(Number.isInteger(version.publishTimestamp) && version.publishTimestamp > 0, `version ${version.version} has a publish timestamp`)
    check(['npm', 'git'].includes(version.source?.type), `version ${version.version} has a valid source`)
    if (version.source?.type === 'git') {
      check(/^[0-9a-f]{40}$/.test(version.source.commit), `version ${version.version} pins a 40-hex commit`)
    }
    check(typeof version.engines?.dsh === 'string', `version ${version.version} declares engines.dsh`)
  }
}

if (failures.length > 0) {
  console.error(`check failed (${failures.length}/${checks.length}):`)
  for (const failure of failures) console.error(`  ✗ ${failure}`)
  process.exitCode = 1
} else {
  console.log(`check passed (${checks.length} checks)`)
}
