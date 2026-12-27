import { describe, expect, it } from 'vitest'
import { validateSetupInput } from '../app/utils/oobe'

describe('validateSetupInput', () => {
  const baseInput = {
    username: 'admin',
    email: 'admin@noa.test',
    password: 'StrongPassword!1',
    confirmPassword: 'StrongPassword!1',
    workspaceName: 'Default Workspace',
    setupTokenRequired: false,
    setupToken: ''
  }

  it('accepts valid setup input', () => {
    expect(validateSetupInput(baseInput)).toBeNull()
  })

  it('requires setup token when setupTokenRequired is true', () => {
    expect(
      validateSetupInput({ ...baseInput, setupTokenRequired: true, setupToken: '  ' })
    ).toBe('请输入初始化口令。')

    expect(
      validateSetupInput({ ...baseInput, setupTokenRequired: true, setupToken: 'secret-token' })
    ).toBeNull()
  })

  it('rejects missing or whitespace usernames and invalid emails', () => {
    expect(validateSetupInput({ ...baseInput, username: ' ' })).toBe('请输入管理员用户名。')
    expect(validateSetupInput({ ...baseInput, username: 'bad name' })).toBe('用户名长度须为 1–64 且不能包含空白字符。')
    expect(validateSetupInput({ ...baseInput, email: 'invalid-email' })).toBe('邮箱格式不正确。')
  })

  it('rejects weak or mismatched passwords', () => {
    expect(
      validateSetupInput({ ...baseInput, password: 'short', confirmPassword: 'short' })
    ).toBe('密码长度至少需要 8 位。')

    expect(
      validateSetupInput({ ...baseInput, confirmPassword: 'DifferentPassword!1' })
    ).toBe('两次输入的密码不一致。')
  })

  it('rejects invalid workspace names', () => {
    expect(validateSetupInput({ ...baseInput, workspaceName: ' ' })).toBe('请输入工作空间名称。')
    expect(validateSetupInput({ ...baseInput, workspaceName: 'a'.repeat(121) })).toBe('工作空间名称长度不能超过 120。')
  })
})
