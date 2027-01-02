# Phase 2 RBAC 规格说明

完整架构决策见 [ADR-0006](../../docs/adr/0006-template-rbac-declarative-attributes-and-authz-telemetry.md)，开发操作规范见 [atlas-authorization SKILL](../../.agents/skills/atlas-authorization/SKILL.md)。

## 目标

1. 用「三层就近覆盖（Specific Wins）」模板优先模型替代粗粒度 `Viewer`/`Member`/`Admin` 固定角色。
2. 提供 14 项 Workspace 权限与 16 项 Project 权限的单源目录（`AtlasPermissions` + `PermissionCatalog`）。
3. 扩展 `GroupProfile` 支持工作区用户组，成员移除时同事务级联清理 ACL、组成员与个人特例。
4. 用声明式 C# 特性 + 全局 `PermissionAuthorizationFilter` + 反射覆盖护栏消除 Controller 散落的裸角色判断。
5. 接入 `Meter("Noa.Atlas.Authz")` / `ActivitySource("Noa.Atlas.Authz")` / 结构化拒绝日志 / `issues.authz_audit_events`。
6. 提供反棋盘式、可扩展前端 UI（主体优先方案编辑器 + 搜索/筛选/分组 + 工作区用户组管理 + 单人特例/诊断抽屉）。

## 非目标

- 不引入云平台 IAM 式全局 Explicit Deny 叠加矩阵。
- 不引入 Jira 式横轴权限 × 纵轴组/用户可编辑大棋盘。
- 不改变 `ProjectVisibility.Private` 仅 Owner 可见的隐私硬护栏。
