import type {
  WorkflowItem,
  WorkflowStateInput,
  WorkflowTransitionInput
} from '../types/atlas'
import type { AtlasTransport } from './transport'

export function createWorkflowsApi(transport: AtlasTransport) {
  const { request } = transport

  return {
    listWorkflows: () => request<WorkflowItem[]>('/api/workflows'),
    createWorkflow: (payload: {
      name: string
      key?: string | null
      description?: string | null
      strictTransitions?: boolean
      states?: WorkflowStateInput[] | null
      transitions?: WorkflowTransitionInput[] | null
    }) =>
      request<WorkflowItem>('/api/workflows', {
        method: 'POST',
        body: JSON.stringify({
          name: payload.name,
          key: payload.key ?? null,
          description: payload.description ?? null,
          strictTransitions: payload.strictTransitions ?? false,
          states: payload.states ?? null,
          transitions: payload.transitions ?? null
        })
      }),
    cloneWorkflow: (
      id: string,
      payload?: { name?: string | null; key?: string | null; description?: string | null }
    ) =>
      request<WorkflowItem>(`/api/workflows/${encodeURIComponent(id)}/clone`, {
        method: 'POST',
        body: JSON.stringify({
          name: payload?.name ?? null,
          key: payload?.key ?? null,
          description: payload?.description ?? null
        })
      }),
    updateWorkflow: (
      id: string,
      payload: {
        name?: string | null
        description?: string | null
        clearDescription?: boolean
        strictTransitions?: boolean | null
        states?: WorkflowStateInput[] | null
        transitions?: WorkflowTransitionInput[] | null
        removedStateMappings?: Record<string, string> | null
      }
    ) =>
      request<WorkflowItem>(`/api/workflows/${encodeURIComponent(id)}`, {
        method: 'PATCH',
        body: JSON.stringify({
          ...payload,
          clearDescription: payload.clearDescription ?? false
        })
      }),
    deleteWorkflow: (id: string) =>
      request<void>(`/api/workflows/${encodeURIComponent(id)}`, {
        method: 'DELETE'
      }),
    setDefaultWorkflow: (id: string) =>
      request<WorkflowItem>(`/api/workflows/${encodeURIComponent(id)}/set-default`, {
        method: 'POST'
      })
  }
}
