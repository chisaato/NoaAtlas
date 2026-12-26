---
status: done
labels:
  - ready-for-agent
  - enhancement
atlas_key: "ATLAS-15"
blocked_by:
  - 01-scoped-settings-layout-and-nav
---

# 工作区设置与个人账号设置拆分为独立界面

## 目标

将工作区设置与个人账号设置彻底分离为两个独立外壳，各自左侧只呈现本作用域导航项。

## 改动范围

1. 新增 `frontend/app/components/WorkspaceSettingsShell.vue`：侧栏头部保留工作区切换器与角色徽章，导航仅包含当前工作区项（`常规`、`成员与角色`），不混入项目、账号或超管入口。
2. 更新 `frontend/app/pages/settings/workspace/index.vue` 与 `members.vue` 改用 `WorkspaceSettingsShell`。
3. 新增 `frontend/app/components/AccountSettingsShell.vue`：侧栏头部展示当前用户头像与名称，导航仅包含个人账号项（`登录与安全`、`活跃会话`、`访问令牌`），顶部提供「退出登录」按钮。
4. 将 `frontend/app/pages/settings/account.vue` 拆分为 `frontend/app/pages/settings/account/index.vue`（本地密码 + OIDC 绑定）、`sessions.vue`（活跃设备会话）与 `tokens.vue`（PAT / MCP 令牌）。

## 验收要点

- 打开工作区设置时侧栏仅围绕当前 Workspace；打开账号设置时侧栏仅围绕当前个人账号。
- `/settings/account` 路由保持不变，与 OIDC 回调逻辑完全兼容。
