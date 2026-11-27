import WebSocket from 'ws'

const expression = process.argv[2]
if (!expression) {
  console.error('usage: node scripts/cdp-eval.mjs "<javascript>"')
  process.exit(2)
}

const port = process.env.CDP_PORT ?? '9222'
const targets = await fetch(`http://127.0.0.1:${port}/json`).then((response) =>
  response.json()
)
const page = targets.find((target) => target.type === 'page')
if (!page) {
  console.error('no page target')
  process.exit(3)
}

const socket = new WebSocket(page.webSocketDebuggerUrl)
await new Promise((resolve, reject) => {
  socket.once('open', resolve)
  socket.once('error', reject)
})

const id = 1
socket.send(
  JSON.stringify({
    id,
    method: 'Runtime.evaluate',
    params: {
      expression,
      awaitPromise: true,
      returnByValue: true,
      userGesture: true
    }
  })
)

const result = await new Promise((resolve, reject) => {
  const timer = setTimeout(() => reject(new Error('CDP timeout')), 60_000)
  socket.on('message', (raw) => {
    const message = JSON.parse(String(raw))
    if (message.id !== id) return
    clearTimeout(timer)
    resolve(message)
  })
})

socket.close()
if (result.error) {
  console.error(JSON.stringify(result.error, null, 2))
  process.exit(4)
}
if (result.result?.exceptionDetails) {
  console.error(JSON.stringify(result.result.exceptionDetails, null, 2))
  process.exit(5)
}
console.log(
  typeof result.result?.result?.value === 'string'
    ? result.result.result.value
    : JSON.stringify(result.result?.result?.value, null, 2)
)

