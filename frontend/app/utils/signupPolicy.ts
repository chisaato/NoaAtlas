import type { SignupPolicy } from '../types/atlas'

export interface SignupPolicyItem {
  label: string
  value: SignupPolicy
}

// 本地自助注册策略选项（与后端 SignupPolicy 三态逐项对应）
export const LOCAL_REGISTRATION_POLICY_ITEMS: SignupPolicyItem[] = [
  { label: '关闭', value: 'Disabled' },
  { label: '仅凭邀请码', value: 'InviteOnly' },
  { label: '公开开放', value: 'Open' }
]

// OIDC 首次登录创号策略选项
export const OIDC_SIGNUP_POLICY_ITEMS: SignupPolicyItem[] = [
  { label: '禁止建号', value: 'Disabled' },
  { label: '仅凭邀请码', value: 'InviteOnly' },
  { label: '允许建号', value: 'Open' }
]

export const INHERIT_POLICY_VALUE = 'inherit' as const

// 单个 OIDC Provider 的覆盖项：继承全局 + 三态
export const PROVIDER_POLICY_OVERRIDE_ITEMS: Array<{ label: string; value: SignupPolicy | typeof INHERIT_POLICY_VALUE }> = [
  { label: '继承全局', value: INHERIT_POLICY_VALUE },
  ...OIDC_SIGNUP_POLICY_ITEMS
]

export interface LoginRegistrationView {
  showRegisterTab: boolean
  requireInviteCode: boolean
  registerTabLabel: string
  disabledHint: string | null
}

// 根据本地注册策略推导登录页展示：Disabled 隐藏注册 Tab；InviteOnly 必填邀请码；Open 无需邀请码
export function resolveLoginRegistrationView(policy: SignupPolicy | undefined): LoginRegistrationView {
  if (policy === 'Open') {
    return { showRegisterTab: true, requireInviteCode: false, registerTabLabel: '注册', disabledHint: null }
  }
  if (policy === 'InviteOnly') {
    return { showRegisterTab: true, requireInviteCode: true, registerTabLabel: '注册（需邀请码）', disabledHint: null }
  }
  return {
    showRegisterTab: false,
    requireInviteCode: false,
    registerTabLabel: '注册',
    disabledHint: '当前未开放自助注册，如需账号请联系实例管理员。'
  }
}

const PROFILE_ERROR_MESSAGES: Record<string, string> = {
  username_already_exists: '该用户名已被占用，请换一个。',
  email_already_exists: '该邮箱已被其他账号使用。',
  invite_code_required: '当前仅限受邀注册，请填写邀请码。',
  invalid_invite_code: '邀请码无效或已被使用。',
  registration_disabled: '当前未开放自助注册。',
  setup_required: '实例尚未完成初始化。'
}

// 将后端稳定错误码翻译为面向用户的中文提示；未知码回落到原始消息
export function describeAuthErrorCode(code: string | undefined | null, fallback: string): string {
  if (code && PROFILE_ERROR_MESSAGES[code]) return PROFILE_ERROR_MESSAGES[code]
  return fallback
}

// 从异常中提取 AtlasApiError.code 并翻译；非 Error 时使用 fallback
export function authErrorMessage(err: unknown, fallback: string): string {
  if (!(err instanceof Error)) return fallback
  const code = (err as Error & { code?: unknown }).code
  return describeAuthErrorCode(typeof code === 'string' ? code : null, err.message || fallback)
}
