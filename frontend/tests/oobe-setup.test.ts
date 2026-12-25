import { describe, expect, it } from 'vitest'
import { deriveWorkspaceSlug, validateSetupInput } from '../app/utils/oobe'

describe('deriveWorkspaceSlug', () => {
  it('converts ASCII names into normalized lowercase slugs', () => {
    expect(deriveWorkspaceSlug('Default Workspace')).toBe('default-workspace')
    expect(deriveWorkspaceSlug('  Acme_Team #1!  ')).toBe('acme-team-1')
  })

  it('falls back to default when input contains no ASCII alphanumeric characters', () => {
    expect(deriveWorkspaceSlug('默认工作空间')).toBe('default')
    expect(deriveWorkspaceSlug('   ')).toBe('default')
  })

  it('truncates slugs to 64 characters without trailing hyphens', () => {
    const longName = `${'a'.repeat(63)} bbb`
    const slug = deriveWorkspaceSlug(longName)
    expect(slug.length).toBeLessThanOrEqual(64)
    expect(slug.endsWith('-')).toBe(false)
  })
})

describe('validateSetupInput', () => {
  const baseInput = {
    username: 'admin',
    email: 'admin@noa.test',
    password: 'StrongPassword!1',
    confirmPassword: 'StrongPassword!1',
    workspaceName: 'Default Workspace',
    workspaceSlug: 'default',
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

  it('rejects invalid workspace names and slugs', () => {
    expect(validateSetupInput({ ...baseInput, workspaceName: ' ' })).toBe('请输入工作空间名称。')
    expect(validateSetupInput({ ...baseInput, workspaceSlug: '-bad-' })).toBe(
      '工作空间 Slug 仅支持小写字母、数字和连字符，且长度不超过 64。'
    )
    expect(validateSetupInput({ ...baseInput, workspaceSlug: '中文' })).toBe(
      '工作空间 Slug 仅支持小写字母、数字和连字符，且长度不超过 64。'
    )
  })
})
