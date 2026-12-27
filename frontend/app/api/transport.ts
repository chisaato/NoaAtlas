import type { createAtlasAuthClient } from '../utils/authClient'

export type AtlasAuthClient = ReturnType<typeof createAtlasAuthClient>

export interface AtlasTransport {
  client: AtlasAuthClient
  request: <T>(path: string, init?: RequestInit) => Promise<T>
}
