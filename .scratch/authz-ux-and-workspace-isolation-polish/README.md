# authz-ux-and-workspace-isolation-polish

Phase 2 RBAC（`ATLAS-107`）上线后的工作区切换防串态修复、项目「共享与授权」重构（Grill Me Q1–Q8）、`@username`/UUID 查找统一、「变更记录」术语对齐及可现场编辑权限总览矩阵。

- 前置 Epic：`ATLAS-107`（[phase2-rbac-and-declarative-authz](../phase2-rbac-and-declarative-authz/README.md)）
- 架构决策：[ADR-0006](../../docs/adr/0006-template-rbac-declarative-attributes-and-authz-telemetry.md)
- 完整规格：[spec.md](./spec.md)
- 线上父任务：`ATLAS-112`

## 已拍板关键决策

1. **切换工作区先清状态再导航**：引入 `metaWorkspaceId` 与 `clearScopedWorkspaceState`，避免在路由未同步前触发跨空间 `403`。
2. **高频操作下沉正文区块头部**：不在高分屏桌面端将「变更记录」「权限诊断」「添加授权」「新建方案」塞入顶栏右上角 `#actions`。
3. **单一查找入口**：合并「添加成员」搜索与 UUID 表单，前后端统一支持单个前导 `@` 剥离与精确 `Guid` 查找。
4. **术语准确化**：授权历史变更统一称「变更记录」，不与「权限诊断」混淆（保留 `workspace.audit.view` 权限键不变）。
5. **受限范围可编辑矩阵**：权限方案两个视角均默认折叠分类；「权限总览」固定 3 角色列（`只读` / `协作` / `管理`）支持现场点击循环切换，特例与用户组收拢于 `UPopover` 弹层，仍不引入 Jira 式无限 N×M 用户/组大棋盘。

## Tickets 与线上映射

| 编号 | Ticket 文件 | 线上 Key | 前置阻塞 | 状态 |
| --- | --- | --- | --- | --- |
| Epic | [spec.md](./spec.md) | `ATLAS-112` | - | done |
| 01 | [01-workspace-switch-scope-isolation.md](./issues/01-workspace-switch-scope-isolation.md) | `ATLAS-113` | - | done |
| 02 | [02-project-access-ui-grill-me-and-badges.md](./issues/02-project-access-ui-grill-me-and-badges.md) | `ATLAS-114` | - | done |
| 03 | [03-member-lookup-change-history-and-inline-matrix.md](./issues/03-member-lookup-change-history-and-inline-matrix.md) | `ATLAS-115` | `ATLAS-114` | done |

## 依赖拓扑

```text
ATLAS-112 (Epic: 授权体验精修、工作区切换防串态与可编辑权限总览矩阵) [relates_to: ATLAS-107]
├── ATLAS-113 (01: 修复切换工作区残留作用域导致跨空间 403 报错)
├── ATLAS-114 (02: 重构项目共享与授权页、全局 Badge 间距与成员权限抽屉)
└── ATLAS-115 (03: 合并添加成员与 @用户名/UUID 查找、统一变更记录文案与可编辑权限总览矩阵) [blocked_by: ATLAS-114]
```
