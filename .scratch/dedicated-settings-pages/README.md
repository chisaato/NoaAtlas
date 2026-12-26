# dedicated-settings-pages 特性进度

- **状态标签**：`done`（分诊标签：`ready-for-agent`, `enhancement`）
- **关联线上任务**：父任务 `ATLAS-8`（子任务 `ATLAS-9`、`ATLAS-10`、`ATLAS-11`）
- **完整规格**：[spec.md](./spec.md)
- **相关术语**：[GLOSSARY.md](../../GLOSSARY.md)
- **关联 ADR**：[0003-workspace-and-project-dual-layer-acl.md](../../docs/adr/0003-workspace-and-project-dual-layer-acl.md)

## 已拍板决策汇总

1. **交互形态**：将「管理工作区」与「管理项目」从弹窗（`WorkspaceModal` / `ProjectModal`）迁移为仿 Linear 的独立设置页面，统一收口在 `/settings/*` 路由空间下。
2. **统一设置外壳（互斥侧栏）**：新增 `SettingsShell.vue`，使用 Nuxt UI v4 `UDashboardGroup` + `UDashboardSidebar` + `UDashboardPanel`；进入 `/settings/*` 后左侧仅显示设置导航栏，不与工作台侧栏并列出现。
3. **路由分层**：
   - `/settings` → 重定向 `/settings/workspace`
   - `/settings/workspace` → 工作区常规设置与危险操作
   - `/settings/workspace/members` → 工作区成员与角色管理
   - `/settings/projects` → 项目设置总览（正式项目树 + 隐性速记本）
   - `/settings/projects/[id]` → 单项目设置（基本信息、工作流、可见范围、子树 ACL）
   - `/settings/account` → 接入同一 `SettingsShell`（保留全部现有账号与安全能力）
4. **弹窗保留边界**：`WorkspaceModal.vue` 与 `ProjectModal.vue` 精简为仅用于「新建工作区」和「新建项目」，移除所有编辑/管理/ACL 逻辑。
5. **后端契约**：完全复用现有 `/api/workspaces/*` 与 `/api/projects/*` 接口，不改动后端与 OpenAPI 契约。

## 垂直切片任务与依赖

| 序号 | Ticket | 线上 Key | Blocked by | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| 01 | [统一设置外壳 SettingsShell 与账号设置接入](./issues/01-settings-shell-and-account-unification.md) | `ATLAS-9` | None | `done` |
| 02 | [工作区常规与成员管理独立设置页](./issues/02-dedicated-workspace-settings-pages.md) | `ATLAS-10` | 01 (`ATLAS-9`) | `done` |
| 03 | [项目设置总览/详情独立页与弹窗清理](./issues/03-dedicated-project-settings-and-modal-cleanup.md) | `ATLAS-11` | 01 (`ATLAS-9`) | `done` |

```text
01 (SettingsShell + /settings/account) ─┬─► 02 (/settings/workspace & /members)
                                        └─► 03 (/settings/projects & /[id] + cleanup)
```

## 验证汇总

- **S3 截图上传实测**：`atlas upload` 成功将两张弹窗截图上传并关联到 `ATLAS-8`（均返回 `isImage: true` 与附件 URL，已嵌入父任务正文）。
- **`just check`**：
  - 后端集成测试：`49 passed / 0 failed`（`Noa.Atlas.IntegrationTests.dll`）
  - Go CLI：`go test -race ./... && go build ./...` 通过
  - 前端 `api:check`：与 `docs/api/openapi.json` 一致
  - 前端 Vitest：`6 test files / 32 tests passed`（含新增 `settings-pages.test.ts`、`typography-guard.test.ts`、`auth-client.test.ts`）
  - 前端 `nuxt typecheck`：通过（`2.54s`）
- **前端生产构建**：`cd frontend && bun run build` 通过（`2.21s`，Client `354.42 kB gzip`）
- **无关改动核对**：`frontend/app/pages/login.vue` 保持原样未修改。
