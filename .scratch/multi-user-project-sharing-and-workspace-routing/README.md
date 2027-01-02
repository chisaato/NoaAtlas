# multi-user-project-sharing-and-workspace-routing

NoaAtlas 多用户单项目共享、GitLab 风格 `Guest` 最小权限隔离与前端显式 `/w/{wsId}/...` URL 路由（Phase 1）。

- 架构决策：[ADR-0005](../../docs/adr/0005-explicit-workspace-url-routing-and-guest-isolation.md)
- 完整规格：[spec.md](./spec.md)
- 线上父任务：`ATLAS-102`（多用户单项目共享、Guest 最小权限隔离与显式 Workspace URL 路由（Phase 1））

## 已拍板关键决策

1. **两层容器模型定型**：保持 `Workspace`（项目组 / 硬隔离容器）→ `Project`（含 `ltree` 子项目树），不引入 Subgroup；`PrincipalType.Group` 用户组管理留待 Phase 2。
2. **`WorkspaceRole.Guest` 严格对齐 GitLab Minimal Access**：仅见显式授权项目；收敛 `ProjectCount`、全空间成员列表、空 `Cycles`、`TaskDetail` 子任务/挂载/周期泄露；Phase 1 禁止 `Guest` 创建顶层及子项目。
3. **确定性授权动线（不做邀请链接状态机）**：采用精确用户名/邮箱查找（禁模糊枚举）+ 项目权限页一步授权（`autoAddWorkspaceGuest: true` 原子补挂 `WorkspaceRole.Guest` + 授予项目 `AclEntry`）。
4. **前端显式 `/w/[wsId]/...` URL 路由 + 后端保留 `X-Workspace-Id`**：彻底切断多 Tab 共享 `localStorage` 导致的 Header Race；跨空间任务链接通过 `TaskIdentifierResolver` 唯一命中回退与 `TaskDetailResponse.WorkspaceId` 自动跳转对齐；跨空间收藏通过显式 `/w/{wsId}/...` 传送门跳转。

## Tickets 与线上映射

| 编号 | Ticket 文件 | 线上 Key | 前置阻塞 | 状态 |
| --- | --- | --- | --- | --- |
| Epic | [spec.md](./spec.md) | `ATLAS-102` | - | done |
| 01 | [01-guest-privacy-isolation-and-permission-hardening.md](./issues/01-guest-privacy-isolation-and-permission-hardening.md) | `ATLAS-103` | - | done |
| 02 | [02-user-lookup-one-step-sharing-and-cross-ws-links.md](./issues/02-user-lookup-one-step-sharing-and-cross-ws-links.md) | `ATLAS-104` | `ATLAS-103` | done |
| 03 | [03-frontend-explicit-workspace-url-routing.md](./issues/03-frontend-explicit-workspace-url-routing.md) | `ATLAS-105` | `ATLAS-104` | done |
| 04 | [04-frontend-guest-ux-one-step-sharing-and-portals.md](./issues/04-frontend-guest-ux-one-step-sharing-and-portals.md) | `ATLAS-106` | `ATLAS-105` | done |

## 依赖拓扑

```text
ATLAS-102 (Epic: Phase 1)
├── ATLAS-103 (01: 后端 Guest 隐私隔离与权限收紧)
├── ATLAS-104 (02: 精确用户查找、一步授权、跨空间短链与星标摘要) [blocked_by: ATLAS-103]
├── ATLAS-105 (03: 前端显式 /w/[wsId]/... URL 路由与状态隔离)   [blocked_by: ATLAS-104]
└── ATLAS-106 (04: 前端 Guest 体验、一步共享 UI 与跨空间星标传送门) [blocked_by: ATLAS-105]
```
