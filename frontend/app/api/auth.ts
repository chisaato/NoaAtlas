import type {
  ActiveSessionItem,
  AdminProviderPolicy,
  AdminSettingsResponse,
  AdminUserItem,
  ApiTokenItem,
  AuthSessionResponse,
  AuthUserInfo,
  CliAuthApproveResponse,
  CliAuthRequestInfo,
  CompleteSetupRequest,
  ExternalIdentityItem,
  InviteCodeItem,
  OidcExchangeResult,
  PublicAuthConfig,
  SignupPolicy,
  UpdateMyProfileRequest
} from '../types/atlas'
import type { AtlasTransport } from './transport'

export function createAuthApi(
  transport: AtlasTransport,
  opts?: { onSetupComplete?: () => void }
) {
  const { client, request } = transport

  return {
    // --- 认证与会话 ---
    getAuthConfig: () => request<PublicAuthConfig>('/api/auth/config'),
    completeSetup: async (payload: CompleteSetupRequest) => {
      const session = await request<AuthSessionResponse>('/api/auth/setup', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      opts?.onSetupComplete?.()
      client.applySession(session)
      return session
    },
    login: async (payload: { login: string; password: string }) => {
      const session = await request<AuthSessionResponse>('/api/auth/login', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      client.applySession(session)
      return session
    },
    register: async (payload: {
      username: string
      displayName?: string
      email?: string
      password: string
      inviteCode?: string
    }) => {
      const session = await request<AuthSessionResponse>('/api/auth/register', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      client.applySession(session)
      return session
    },
    logout: async () => {
      const snap = client.snapshot()
      try {
        if (snap.refreshToken) {
          await client.authFetch('/api/auth/logout', {
            method: 'POST',
            body: JSON.stringify({ refreshToken: snap.refreshToken })
          })
        }
      } finally {
        client.clearSession()
      }
    },
    logoutAll: async () => {
      try {
        await request<void>('/api/auth/logout-all', { method: 'POST' })
      } finally {
        client.clearSession()
      }
    },
    updateMyProfile: async (payload: UpdateMyProfileRequest) => {
      const user = await request<AuthUserInfo>('/api/auth/me', {
        method: 'PATCH',
        body: JSON.stringify(payload)
      })
      client.updateUser(user)
      return user
    },
    listSessions: () => request<ActiveSessionItem[]>('/api/auth/sessions'),
    revokeSession: (familyId: string) =>
      request<void>(`/api/auth/sessions/${encodeURIComponent(familyId)}`, { method: 'DELETE' }),
    changePassword: (payload: { currentPassword?: string; newPassword: string }) =>
      request<{ hasPassword: boolean }>('/api/auth/password', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),

    // --- OIDC 与外部身份 ---
    buildOidcLoginUrl: (providerKey: string, returnUrl: string) =>
      client.resolveUrl(`/api/auth/oidc/${encodeURIComponent(providerKey)}/login?returnUrl=${encodeURIComponent(returnUrl)}`),
    startOidcLink: (providerKey: string, returnUrl: string) =>
      request<{ authorizeUrl: string }>(`/api/auth/oidc/${encodeURIComponent(providerKey)}/link/start`, {
        method: 'POST',
        body: JSON.stringify({ returnUrl })
      }),
    exchangeOidcCode: async (code: string) => {
      const res = await request<OidcExchangeResult>('/api/auth/oidc/exchange', {
        method: 'POST',
        body: JSON.stringify({ code })
      })
      if (res.outcome === 'session') {
        client.applySession({
          accessToken: res.accessToken,
          accessExpiresAt: res.accessExpiresAt,
          refreshToken: res.refreshToken,
          refreshExpiresAt: res.refreshExpiresAt,
          user: res.user
        })
      }
      return res
    },
    linkExistingOidc: async (payload: { ticket: string; login: string; password: string }) => {
      const session = await request<AuthSessionResponse>('/api/auth/oidc/link-existing', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      client.applySession(session)
      return session
    },
    createUserFromOidc: async (payload: {
      ticket: string
      username: string
      displayName?: string
      email?: string
      inviteCode?: string
    }) => {
      const session = await request<AuthSessionResponse>('/api/auth/oidc/create-user', {
        method: 'POST',
        body: JSON.stringify(payload)
      })
      client.applySession(session)
      return session
    },
    listIdentities: () => request<{ hasPassword: boolean; identities: ExternalIdentityItem[] }>('/api/auth/identities'),
    unlinkIdentity: (id: string) =>
      request<void>(`/api/auth/identities/${encodeURIComponent(id)}`, { method: 'DELETE' }),

    // --- 个人访问令牌 PAT ---
    listTokens: () => request<ApiTokenItem[]>('/api/tokens'),
    createToken: (payload: { name: string; principalId?: string; expiresInDays?: number }) =>
      request<{ id: string; name: string; tokenPrefix: string; plainTextToken: string; expiresAt?: string | null }>('/api/tokens', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    revokeToken: (id: string) =>
      request<void>(`/api/tokens/${encodeURIComponent(id)}`, { method: 'DELETE' }),

    // --- 超管后台 ---
    getAdminSettings: () => request<AdminSettingsResponse>('/api/admin/settings'),
    updateAdminSettings: (payload: {
      localRegistrationPolicy?: SignupPolicy
      oidcSignupPolicy?: SignupPolicy
      providerPolicies?: Record<string, AdminProviderPolicy>
    }) =>
      request<AdminSettingsResponse>('/api/admin/settings', {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),
    listAdminUsers: () => request<AdminUserItem[]>('/api/admin/users'),
    createAdminUser: (payload: {
      username: string
      displayName?: string
      email?: string
      password?: string
      isInstanceAdmin?: boolean
    }) =>
      request<AdminUserItem>('/api/admin/users', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    updateAdminUser: (
      principalId: string,
      payload: { isInstanceAdmin?: boolean; isDisabled?: boolean; displayName?: string }
    ) =>
      request<AdminUserItem>(`/api/admin/users/${encodeURIComponent(principalId)}`, {
        method: 'PATCH',
        body: JSON.stringify(payload)
      }),
    listInvites: () => request<InviteCodeItem[]>('/api/admin/invites'),
    createInvite: (payload: { note?: string; maxUses?: number; expiresInDays?: number }) =>
      request<{
        id: string
        codePrefix: string
        plainTextCode: string
        note?: string | null
        maxUses: number
        expiresAt?: string | null
      }>('/api/admin/invites', {
        method: 'POST',
        body: JSON.stringify(payload)
      }),
    revokeInvite: (id: string) =>
      request<void>(`/api/admin/invites/${encodeURIComponent(id)}`, { method: 'DELETE' }),

    // --- CLI 浏览器 PKCE 授权 ---
    getCliAuthRequest: (requestId: string) =>
      request<CliAuthRequestInfo>(`/api/auth/cli/authorize/${encodeURIComponent(requestId)}`),
    approveCliAuthRequest: (requestId: string, coAuthorName?: string | null) =>
      request<CliAuthApproveResponse>(`/api/auth/cli/authorize/${encodeURIComponent(requestId)}/approve`, {
        method: 'POST',
        body: JSON.stringify({ coAuthorName: coAuthorName?.trim() || null })
      }),
    denyCliAuthRequest: (requestId: string) =>
      request<void>(`/api/auth/cli/authorize/${encodeURIComponent(requestId)}/deny`, {
        method: 'POST'
      })
  }
}
