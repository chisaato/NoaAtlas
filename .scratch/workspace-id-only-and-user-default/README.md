# workspace-id-only-and-user-default 特性进度

- **状态标签**：`done`（分诊标签：`ready-for-agent`, `enhancement`）
- **关联线上任务**：父任务 `ATLAS-22`（子任务 `ATLAS-23`、`ATLAS-24`、`ATLAS-25`）
- **完整规格**：[spec.md](./spec.md)
- **执行优先级**：**先于** `.scratch/pwa-offline-sync-and-skeleton/` 实施（确保 PWA 缓存键与离线队列直接基于纯 UUID `workspaceId` 构建）

## 已拍板决策汇总

1. **Q11（纯 UUIDv7 标识）**：彻底移除 `Workspace.Slug`，后端路由、`X-Workspace-Id` Header、前端缓存键与 CLI 配置统一使用不可变 `Workspace.Id`（UUIDv7）；`atlas workspace use` 在客户端侧按当前用户可见空间名称解析出 UUID。
2. **Q12（拆分与先后顺序）**：独立拆分为 Breaking Change Spec + ADR，先落盘建档，实际编码时先于 PWA 离线缓存与页面持久化推进。
3. **Q13（最小干净闭环）**：一并将实例级 `Workspace.IsDefault` 演进为用户级 `WorkspaceMember.IsDefault` + `InstanceSettings.WorkspaceOnboardingMode`（兼容单团队共享空间与多租户每人独立个人空间）；暂不动 `Project.KeyPrefix` / `TaskItem.ShortKey` 全局唯一约束。

## 垂直切片任务与依赖

| 序号 | Ticket | 线上 Key | Blocked by | 状态 |
| :--- | :--- | :--- | :--- | :--- |
| 01 | [移除 Workspace.Slug 数据库约束、模型与纯 GUID API 契约](./issues/01-remove-workspace-slug-db-and-api.md) | `ATLAS-23` | None | `todo` |
| 02 | [默认工作区演进为用户级默认并新增实例新用户归属策略](./issues/02-user-default-workspace-and-onboarding-policy.md) | `ATLAS-24` | 01 (`ATLAS-23`) | `todo` |
| 03 | [同步 OpenAPI 契约、改造 Go CLI 与前端工作区/超管页并补齐 ADR-0004](./issues/03-sync-contract-cli-frontend-and-adr.md) | `ATLAS-25` | 01 (`ATLAS-23`), 02 (`ATLAS-24`) | `done` |
