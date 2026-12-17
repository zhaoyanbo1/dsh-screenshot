#!/usr/bin/env node
/**
 * Host 半边的离线路由测试：不启动 DSH，用一个假的 cordis 上下文把真实路由挂到
 * 本机端口上，然后按 Client 半边的调用顺序完整走一遍。
 *
 *   node scripts/host-smoke.mjs
 *
 * 覆盖：/status、/warmup、POST /capture（用 debugRect 跳过人工框选）、
 * GET /captures/<id>.png、POST /diag、GET /diag，以及未知路径的 404。
 */
import http from 'node:http'

// debugRect 必须在导入 index.js 之前打开（模块加载时读一次）。
process.env.DSH_SCREENSHOT_DEBUG = '1'

const failures = []
const checks = []
function check(condition, message) {
  checks.push(message)
  if (!condition) failures.push(message)
  console.log(`${condition ? 'ok  ' : 'FAIL'}  ${message}`)
}

const mod = await import('../index.js')
const { decodePng } = await import('./lib/png.mjs')

const routes = []
const logs = []
const ctx = {
  logger: {
    info: (message) => logs.push(`info: ${message}`),
    warn: (message) => logs.push(`warn: ${message}`),
  },
  inject(services, callback) {
    callback({
      effect(factory) {
        factory()
      },
      webServer: {
        register(route) {
          routes.push(route)
          return () => {}
        },
      },
    })
  },
}

mod.apply(ctx)
check(routes.length === 1, `apply() 注册了 1 条路由（实际 ${routes.length}）`)
check(routes[0]?.path === mod.ROUTE_PREFIX, `路由前缀是 ${mod.ROUTE_PREFIX}`)
check(routes[0]?.auth === 'required', `路由声明 auth: 'required'（实际 ${String(routes[0]?.auth)}）`)
if (routes.length !== 1) {
  console.error(logs.join('\n'))
  process.exit(1)
}

const route = routes[0]
const server = http.createServer((request, response) => {
  if (String(request.url ?? '').startsWith(route.path)) {
    void route.handler(request, response)
    return
  }
  response.writeHead(404, { 'content-type': 'text/plain' })
  response.end('not found')
})
await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve))
const origin = `http://127.0.0.1:${server.address().port}`
const base = `${origin}${mod.ROUTE_PREFIX}`

try {
  /* ---- 1. 状态 ---- */
  const statusResponse = await fetch(`${base}/status`)
  const status = await statusResponse.json()
  check(statusResponse.status === 200 && status.ok === true, 'GET /status 返回 ok')
  check(status.plugin === 'dsh-screenshot', `status.plugin = ${String(status.plugin)}`)
  check(status.supported === true, '当前平台在支持范围内')
  check(status.helper?.kind === (process.platform === 'win32' ? 'csharp' : 'swift'), `helper.kind = ${String(status.helper?.kind)}`)

  /* ---- 2. 预热编译 ---- */
  const warmup = await (await fetch(`${base}/warmup`, { method: 'POST' })).json()
  check(warmup.ok === true, `POST /warmup 编译成功（built=${String(warmup.built)}）`)

  /* ---- 3. 截屏（debugRect 跳过人工框选） ---- */
  const rect = { x: 24, y: 24, width: 160, height: 120 }
  const captureResponse = await fetch(`${base}/capture`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ mode: 'keep', debugRect: rect }),
  })
  const capture = await captureResponse.json()
  check(captureResponse.status === 200 && capture.ok === true, `POST /capture 成功（reason=${String(capture.reason ?? '-')} ${String(capture.message ?? '')}）`)
  check(capture.width === rect.width && capture.height === rect.height, `截图尺寸 ${String(capture.width)}×${String(capture.height)} 等于 debugRect`)
  check(typeof capture.url === 'string' && capture.url.startsWith(mod.ROUTE_PREFIX), '返回了同源的图片 URL')

  /* ---- 4. 取回图片 ---- */
  if (typeof capture.url === 'string') {
    const imageResponse = await fetch(`${origin}${capture.url}`)
    const bytes = Buffer.from(await imageResponse.arrayBuffer())
    check(imageResponse.status === 200, `GET ${capture.url} 返回 200`)
    check(imageResponse.headers.get('content-type') === 'image/png', '图片 content-type 是 image/png')
    const image = decodePng(bytes)
    check(image.width === rect.width && image.height === rect.height, `取回的 PNG 是 ${image.width}×${image.height}`)
  }

  /* ---- 5. 诊断日志 ---- */
  const diagPost = await (await fetch(`${base}/diag`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ stage: 'host-smoke', ok: true }),
  })).json()
  check(diagPost.ok === true, 'POST /diag 写入成功')
  const diagText = await (await fetch(`${base}/diag?lines=20`)).text()
  check(diagText.includes('host-smoke'), 'GET /diag 能读回刚写的诊断')

  /* ---- 6. hide 模式（宿主进程没有窗口，应当照常出图） ---- */
  const hideCapture = await (await fetch(`${base}/capture`, {
    method: 'POST',
    headers: { 'content-type': 'application/json' },
    body: JSON.stringify({ mode: 'hide', debugRect: rect }),
  })).json()
  check(hideCapture.ok === true, 'hide 模式在无窗口进程上也能出图')

  /* ---- 7. 未知路径 ---- */
  const missing = await fetch(`${base}/nope`)
  check(missing.status === 404, '未知路径返回 404')
} finally {
  await new Promise((resolve) => server.close(resolve))
}

if (failures.length > 0) {
  console.error(`\nhost smoke failed (${failures.length}/${checks.length})`)
  for (const failure of failures) console.error(`  ✗ ${failure}`)
  if (logs.length > 0) console.error(`\nlogger:\n${logs.join('\n')}`)
  process.exitCode = 1
} else {
  console.log(`\nhost smoke passed (${checks.length} checks)`)
}
