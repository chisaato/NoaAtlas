# scoped-settings-and-admin-shells 特性进度

- **状态标签**：`done`（分诊标签：`ready-for-agent`, `enhancement`）
- **关联线上任务**：父任务 `ATLAS-12`（子任务 `ATLAS-13`、`ATLAS-14`、`ATLAS-15`、`ATLAS-16`）
- **完整规格**：[spec.md](./spec.md)
- **前置特性**：[dedicated-settings-pages](../dedicated-settings-pages/README.md)（`ATLAS-8`）

## 已拍板决策汇总

1. **按职责严格隔离 4 套管理/设置上下文**（共用底层 `ScopedSettingsLayout.vue`）：
   - **实例超管后台**（`/admin/*`，`AdminSettingsShell.vue`）：左栏导航 + 右侧内容，拆分为 `认证与注册策略`（`/admin`）、`用户管理`（`/admin/users`）、`邀请码`（`/admin/invites`）、`任务关联类型`（`/admin/link-types`）。
   - **工作区设置**（`/settings/workspace/*`，`WorkspaceSettingsShell.vue`）：仅围绕当前 Workspace（`常规`、`成员与角色`），左侧不再混入项目树、账号或超管入口，为后续工作区级权限策略、模板、工作流状态流转留出独立空间。
   - **个人账号设置**（`/settings/account/*`，`AccountSettingsShell.vue`）：仅围绕当前用户个人账号与安全，拆分为 `登录与安全`（`/settings/account`）、`活跃会话`（`/settings/account/sessions`）、`访问令牌`（`/settings/account/tokens`），不包含工作区与项目导航。
   - **单项目设置**（`/settings/projects/[id]/*`，`ProjectSettingsShell.vue`）：仅围绕当前打开的单个 Project，拆分为 `常规与工作流`（`/settings/projects/[id]`）与 `共享与授权`（`/settings/projects/[id]/access`），侧栏头部展示所属工作区上下文，并在工作流与前缀设置上以徽章显式区分「继承默认」与「项目覆写」。
2. **移除混排外壳**：删除旧版四合一 `SettingsShell.vue`，避免不同作用域的导航项互相串场。
3. **后端契约**：完全复用既有 `/api/admin/*`、`/api/auth/*`、`/api/workspaces/*`、`/api/projects/*` 接口，不修改后端与 OpenAPI 契约。

## 垂直切片任务与依赖

| 序号 | Ticket | 线上 Key | Blocked by | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| 01 | [通用 ScopedSettingsLayout 底座与路由工具扩展](./issues/01-scoped-settings-layout-and-nav.md) | `ATLAS-13` | None | `done` |
| 02 | [超管后台拆分为左栏右内容多页架构](./issues/02-admin-console-sidebar-split.md) | `ATLAS-14` | 01 (`ATLAS-13`) | `done` |
| 03 | [工作区设置与个人账号设置拆分为独立界面](./issues/03-workspace-and-account-scoped-shells.md) | `ATLAS-15` | 01 (`ATLAS-13`) | `done` |
| 04 | [单项目独立设置界面、继承覆写语义与旧外壳清理](./issues/04-project-scoped-shell-and-cleanup.md) | `ATLAS-16` | 01 (`ATLAS-13`) | `done` |

```text
01 (ScopedSettingsLayout + nav) ─┬─► 02 (/admin/* 左栏右内容)
                                 ├─► 03 (/settings/workspace/* 与 /settings/account/* 隔离)
                                 └─► 04 (/settings/projects/[id]/* 独立外壳 + 清理)
```

## 验证汇总

- **前端校验与构建**：
  - `bun run api:check`：与 `docs/api/openapi.json` 完全一致
  - `bun run test`：Vitest `6 test files / 36 tests passed`（含 4 套外壳隔离守卫、旧文件移除守卫、`typography-guard.test.ts`、`auth-client.test.ts`）
  - `bun run typecheck`：通过（`2.59s`）
  - `bun run build`：通过（`2.23s`，Client `367.65 kB gzip`）
- **后端与 CLI 影响**：本次未改动后端、CLI 或 OpenAPI 契约（上一轮 `ATLAS-8` 已验证 `just check` 全绿，后端 49/49、CLI race+build 通过）。
- **无关改动核对**：`frontend/app/pages/login.vue` 保持原样未修改。
