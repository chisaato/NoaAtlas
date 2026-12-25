const WORKSPACE_SLUG_REGEX = /^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?$/

export interface SetupValidationInput {
  username: string
  email?: string
  password: string
  confirmPassword: string
  workspaceName: string
  workspaceSlug: string
  setupTokenRequired: boolean
  setupToken: string
}

/**
 * 将工作空间名称推导为合法的 ASCII slug；无可用字符时回退为 'default'。
 */
export function deriveWorkspaceSlug(name: string): string {
  const lowered = name.trim().toLowerCase()
  const cleaned = lowered
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')

  if (!cleaned) {
    return 'default'
  }

  return cleaned.length > 64 ? cleaned.slice(0, 64).replace(/-+$/g, '') || 'default' : cleaned
}

/**
 * 在提交 OOBE 初始化请求前执行前端字段校验，返回首个可读错误信息或 null。
 */
export function validateSetupInput(input: SetupValidationInput): string | null {
  if (input.setupTokenRequired && !input.setupToken.trim()) {
    return '请输入初始化口令。'
  }

  const username = input.username.trim().toLowerCase()
  if (!username) {
    return '请输入管理员用户名。'
  }
  if (username.length > 64 || /\s/.test(username)) {
    return '用户名长度须为 1–64 且不能包含空白字符。'
  }

  const email = input.email?.trim()
  if (email && (email.length > 254 || !email.includes('@'))) {
    return '邮箱格式不正确。'
  }

  if (!input.password) {
    return '请输入管理员密码。'
  }
  if (input.password.length < 8) {
    return '密码长度至少需要 8 位。'
  }
  if (input.password !== input.confirmPassword) {
    return '两次输入的密码不一致。'
  }

  const workspaceName = input.workspaceName.trim()
  if (!workspaceName) {
    return '请输入工作空间名称。'
  }
  if (workspaceName.length > 120) {
    return '工作空间名称长度不能超过 120。'
  }

  const workspaceSlug = input.workspaceSlug.trim().toLowerCase()
  if (!workspaceSlug) {
    return '请输入工作空间标识（Slug）。'
  }
  if (workspaceSlug.length > 64 || !WORKSPACE_SLUG_REGEX.test(workspaceSlug)) {
    return '工作空间 Slug 仅支持小写字母、数字和连字符，且长度不超过 64。'
  }

  return null
}
