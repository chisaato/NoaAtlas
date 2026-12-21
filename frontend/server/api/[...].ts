import { proxyRequest } from 'h3'

export default defineEventHandler((event) => {
  const config = useRuntimeConfig(event)
  const targetBase =
    (globalThis as { process?: { env?: Record<string, string | undefined> } }).process?.env?.NOA_API_TARGET ||
    config.apiTarget ||
    'http://127.0.0.1:5000'

  const targetUrl = `${targetBase.replace(/\/$/, '')}${event.path}`
  return proxyRequest(event, targetUrl)
})
