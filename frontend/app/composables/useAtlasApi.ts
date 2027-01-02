import { createAtlasAuthClient, type AuthSessionClearReason } from '../utils/authClient'
import { clearAtlasMemoryCache, purgeAllAtlasOfflineCache, syncAtlasCacheOwner } from './useAtlasCache'
import { readStorageString } from '../utils/storage'
import { createAttachmentsApi } from '../api/attachments'
import { createAuthApi } from '../api/auth'
import { createLabelsApi } from '../api/labels'
import { createPermissionsApi } from '../api/permissions'
import { buildStarMapQuery, createStarMapApi, type StarMapParams } from '../api/starmap'
import { buildListTasksQuery, buildTaskActivitiesQuery, createTasksApi, type ListTasksParams } from '../api/tasks'
import type { AtlasTransport } from '../api/transport'
import { createWorkflowsApi } from '../api/workflows'
import { createWorkspacesApi, type JqlValidationResult } from '../api/workspaces'
import type { AuthSessionResponse } from '../types/atlas'

export {
  buildListTasksQuery,
  buildStarMapQuery,
  buildTaskActivitiesQuery
}
export type {
  JqlValidationResult,
  ListTasksParams,
  StarMapParams
}

const clientsByApp = new WeakMap<object, ReturnType<typeof createAtlasAuthClient>>()

export function useAtlasApi() {
  const nuxtApp = useNuxtApp()
  const config = useRuntimeConfig()
  const activePrincipalId = useState<string | null>('atlas-principal-id', () => null)
  const activeWorkspaceId = useState<string | null>('atlas-active-workspace-id', () => readStorageString('noa_atlas_workspace_id'))
  const authUser = useState<AuthSessionResponse['user'] | null>('atlas-auth-user', () => null)
  const authTransientMessage = useState<string | null>('atlas-auth-transient-msg', () => null)

  const existingClient = clientsByApp.get(nuxtApp)
  const client = existingClient ?? createAtlasAuthClient({
    apiBaseUrl: config.public.apiBaseUrl,
    devMockPrincipalId: () => activePrincipalId.value,
    getWorkspaceId: () => activeWorkspaceId.value,
    onSessionUpdated: (u) => {
      authUser.value = u
      authTransientMessage.value = null
      void syncAtlasCacheOwner(u?.principalId)
    },
    onSessionCleared: (reason?: AuthSessionClearReason) => {
      authUser.value = null
      if (reason === 'expired') {
        clearAtlasMemoryCache()
        return
      }
      void purgeAllAtlasOfflineCache()
    }
  })
  if (!existingClient) {
    clientsByApp.set(nuxtApp, client)
  }

  const transport: AtlasTransport = {
    client,
    async request<T>(path: string, init?: RequestInit): Promise<T> {
      try {
        const result = await client.requestJson<T>(path, init)
        if (authTransientMessage.value) {
          authTransientMessage.value = null
        }
        return result
      } catch (err) {
        if (err instanceof Error && err.name === 'AuthTransientError') {
          authTransientMessage.value = err.message
        }
        throw err
      }
    }
  }

  return {
    activePrincipalId,
    activeWorkspaceId,
    authUser,
    authTransientMessage,
    authClient: client,
    ...createAuthApi(transport, {
      onSetupComplete: () => {
        activeWorkspaceId.value = null
        if (typeof window !== 'undefined') {
          try {
            window.localStorage.removeItem('noa_atlas_workspace_id')
          } catch {
            // 忽略受限存储模式异常
          }
        }
      }
    }),
    ...createWorkspacesApi(transport),
    ...createWorkflowsApi(transport),
    ...createTasksApi(transport),
    ...createLabelsApi(transport),
    ...createPermissionsApi(transport),
    ...createStarMapApi(transport),
    ...createAttachmentsApi(transport)
  }
}
